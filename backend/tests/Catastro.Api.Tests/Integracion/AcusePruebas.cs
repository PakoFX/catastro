using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Tramites;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// RF-TRA-03: al enviar a revisión una cédula o constancia se encola el acuse de recibo (con lo ya anexado); el worker lo firma con la llave del
/// sistema, el verificador público lo reconoce por su QR y solo quien ve el trámite lo descarga.
/// Genera PDF con Typst (Docker o TYPST_BIN), igual que <see cref="EmisionPruebas"/>.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class AcusePruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode, JsonElement)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static async Task Subir(HttpClient http, string folio, string tipo)
    {
        using var form = new MultipartFormDataContent("XLIMITEX") { { new StringContent(tipo), "tipo" } };
        form.Add(new ByteArrayContent("%PDF-1.4\n% prueba\n"u8.ToArray()), "archivo", "doc.pdf");
        var r = await http.PostAsync(U($"/api/v1/tramites/{folio}/documentos"), form);
        Assert.True(r.IsSuccessStatusCode, $"subir {tipo}: {await r.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task Rf_Tra_03_AcuseFirmadoUnoPorTramiteYSoloParaQuienLoVe()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        await using var conexion = new NpgsqlConnection(dueno);
        // La llave de firma del sistema: la de un Director, como en la cédula y el recibo.
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var correoDir = await conexion.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(dueno, ruta, kid, correoDir!, TextWriter.Null);
        var firmador = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        var emisor = new EmisorAcuses(
            api.Services.GetRequiredService<PgSistema>(), firmador, api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorAcuses>.Instance);

        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));

        var (e, t) = await Leer(await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio })));
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        var tramite = await conexion.ExecuteScalarAsync<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });
        const string encolado = "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'emitir_acuse' AND (payload->>'tramite_id')::bigint = @tramite)";
        // Al pedirlo todavía no hay documentos: el acuse diría «Sin anexar». Sale al enviar el expediente a revisión.
        Assert.False(await conexion.ExecuteScalarAsync<bool>(encolado, new { tramite }), "el acuse no sale al pedir el trámite");
        foreach (var r in t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()))
        {
            await Subir(ca, folio, r.GetProperty("clave").GetString()!);
        }
        await Escenario.EnviarARevision(ca, folio);
        Assert.True(await conexion.ExecuteScalarAsync<bool>(encolado, new { tramite }), "el acuse va al outbox al enviar a revisión");

        var pdf = $"/api/v1/tramites/{folio}/acuse/pdf";
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U(pdf))).StatusCode); // aún no lo emite el worker

        // Un reintento del worker no deja un segundo acuse.
        var acuse = await emisor.Emitir(new TramiteId(tramite));
        Assert.Equal($"ACU-{folio}", acuse.Folio);
        Assert.Equal(acuse, await emisor.Emitir(new TramiteId(tramite)));
        Assert.Equal(1, await conexion.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM tramites.documento_emitido WHERE tramite_id = @tramite AND tipo = 'acuse'", new { tramite }));
        Assert.Equal(1, await conexion.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM tramites.acuse_solicitud WHERE tramite_id = @tramite AND documento_emitido_id IS NOT NULL", new { tramite }));

        // Lo descarga quien pidió el trámite y el personal; otra cuenta no (404, no revela que existe).
        var propio = await ca.GetAsync(U(pdf));
        Assert.Equal(HttpStatusCode.OK, propio.StatusCode);
        Assert.Equal("application/pdf", propio.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString((await propio.Content.ReadAsByteArrayAsync())[..5]), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await ges.GetAsync(U(pdf))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adm.GetAsync(U(pdf))).StatusCode); // DIO-14: solo lee trámites
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U(pdf))).StatusCode);

        // El QR: el verificador público comprueba la firma Ed25519 y responde «vigente» (sin vencimiento, RF-44).
        using var anonimo = api.CreateClient();
        var (ev, v) = await Leer(await anonimo.GetAsync(U($"/api/v1/verificar/{acuse.Uuid}")));
        Assert.Equal(HttpStatusCode.OK, ev);
        Assert.Equal(("vigente", "acuse", acuse.Folio), (v.GetProperty("resultado").GetString(), v.GetProperty("tipo").GetString(), v.GetProperty("folio").GetString()));
        Assert.Equal(JsonValueKind.Null, v.GetProperty("vigente_hasta").ValueKind);
    }

    /// <summary>
    /// #992: la condición larga de un requisito (la del plano topográfico del alta) aplastaba la columna «Documento»: las
    /// letras se encimaban y la lista se iba a otra hoja. Con el ancho repartido, el acuse cabe en una.
    /// </summary>
    [Fact]
    public async Task Rf_Tra_03_UnaCondicionLargaNoAplastaLosNombresDeLosDocumentos()
    {
        var datos = new DatosAcuse(
            new TramiteId(1), "CAT-2026-000001", TipoTramite.Alta, new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero), new DateOnly(2027, 1, 15),
            null, null, "Avenida Ignacio Zaragoza 404", "Centro", "DEMO CIU", "DEMO CIU", null);
        Requisito[] requisitos =
        [
            new("ACTA_CONSTITUTIVA", "Acta constitutiva", true, null),
            new("CROQUIS", "Croquis de localización", true, null),
            new("DOCUMENTO_EXENTO", "Documento que acredita el bien municipal, ejido o institución", true, null),
            new("ESCRITURA", "Escritura o título de propiedad", true, null),
            new("INE", "Identificación oficial (INE)", true, null),
            new("PODER", "Poder notarial del representante legal", true, null),
            new("CARTA_PODER", "Instrumento público o carta poder notariada", false, "Solo si el predio es de otra persona: instrumento público o carta poder notariada"),
            new("PLANO_TOPOGRAFICO", "Plano topográfico con cuadro de construcción", false,
                "Con vértices en coordenadas UTM, rumbos, distancias y colindancias. PDF, JPG o PNG. Si no lo tienes, las medidas se toman en la visita."),
        ];
        var pdf = await new Typst(NullLogger<Typst>.Instance).Acuse(
            EmisorAcuses.Formato(datos, requisitos, "ACU-CAT-2026-000001", "https://ejemplo/verificar", "kid"));
        Assert.Contains("/Count 1/", System.Text.Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    /// <summary>#986: la constancia de una persona física no pide documentos; el acuse lo dice en lugar de una tabla vacía.</summary>
    [Fact]
    public async Task Rf_Tra_03_ElAcuseSinDocumentosSeImprime()
    {
        var datos = new DatosAcuse(
            new TramiteId(1), "CAT-2026-000001", TipoTramite.NoAdeudo, new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero), new DateOnly(2027, 1, 15),
            null, null, "Avenida Ignacio Zaragoza 404", "Centro", "DEMO CIU", "DEMO CIU", null);
        var pdf = await new Typst(NullLogger<Typst>.Instance).Acuse(
            EmisorAcuses.Formato(datos, [], "ACU-CAT-2026-000001", "https://ejemplo/verificar", "kid"));
        Assert.Contains("/Count 1/", System.Text.Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }

    /// <summary>#677: el alta y los movimientos también llevan acuse, y sale con el nombre del trámite y sin clave si no la hay.</summary>
    [Fact]
    public async Task Rf_Tra_03_AltaYSubdivisionTambienLlevanAcuse()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        await using var conexion = new NpgsqlConnection(dueno);
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var correoDir = await conexion.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(dueno, ruta, kid, correoDir!, TextWriter.Null);
        var firmador = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        var emisor = new EmisorAcuses(
            api.Services.GetRequiredService<PgSistema>(), firmador, api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorAcuses>.Instance);

        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predioId);
        var colonia = await conexion.ExecuteScalarAsync<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(330000, 2000000, 331000, 2001000, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre = $"Colonia acuse {Guid.CreateVersion7():N}" });

        var solicitudes = new (string Ruta, object Cuerpo, string Tipo)[]
        {
            ("/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "123", colonia_id = colonia, domicilio = "Calle Prueba 12" }, "Alta de predio"),
            ("/api/v1/tramites/movimiento", new { tipo = "subdivision", predios = new[] { predio } }, "Subdivisión de predio"),
        };
        foreach (var (rutaSolicitud, cuerpo, tipo) in solicitudes)
        {
            var (e, t) = await Leer(await ca.PostAsync(U(rutaSolicitud), JsonContent.Create(cuerpo)));
            Assert.True(e == HttpStatusCode.Created, $"{tipo}: {t}");
            var folio = t.GetProperty("folio").GetString()!;
            var tramite = await conexion.ExecuteScalarAsync<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });

            var acuse = await emisor.Emitir(new TramiteId(tramite));
            var pdf = await ca.GetAsync(U($"/api/v1/tramites/{folio}/acuse/pdf"));
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            using var anonimo = api.CreateClient();
            var (ev, v) = await Leer(await anonimo.GetAsync(U($"/api/v1/verificar/{acuse.Uuid}")));
            Assert.Equal((HttpStatusCode.OK, "vigente", "acuse"), (ev, v.GetProperty("resultado").GetString(), v.GetProperty("tipo").GetString()));
        }
    }

    /// <summary>
    /// #1140: la pantalla preguntaba por el PDF y, si el trabajo fallaba, se quedaba en «Preparando…». Ahora la API dice
    /// en qué va el acuse y, si falló, el solicitante pide otro intento (una vez: repetirlo no llena la cola).
    /// </summary>
    [Fact]
    public async Task Issue_1140_ElAcuseDiceEnQueVaYSiFallaSeReintenta()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(a));
        var (e, t) = await Leer(await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio })));
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        var tramite = await Escenario.Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });
        var estado = $"/api/v1/tramites/{folio}/acuse";
        var reintentar = $"/api/v1/tramites/{folio}/acuse/reintentar";
        async Task<string?> Estado(HttpResponseMessage r)
        {
            var (s, d) = await Leer(r);
            Assert.Equal(HttpStatusCode.OK, s);
            return d.GetProperty("estado").GetString();
        }
        const string trabajos = "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'emitir_acuse' AND (payload->>'tramite_id')::bigint = @tramite";

        // Antes de enviarlo no hay acuse que preparar, y reintentar no encola nada.
        Assert.Equal("sin_acuse", await Estado(await ca.GetAsync(U(estado))));
        Assert.Equal("sin_acuse", await Estado(await ca.PostAsync(U(reintentar), null)));
        Assert.Equal(0, await Escenario.Escalar<long>(trabajos, new { tramite }));

        foreach (var r in t.GetProperty("requisitos").EnumerateArray().Where(r => r.GetProperty("obligatorio").GetBoolean()))
        {
            await Subir(ca, folio, r.GetProperty("clave").GetString()!);
        }
        await Escenario.EnviarARevision(ca, folio);
        Assert.Equal("preparando", await Estado(await ca.GetAsync(U(estado))));
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U(estado))).StatusCode); // otra cuenta no lo ve
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PostAsync(U(reintentar), null)).StatusCode);

        // Preparándose, reintentar no hace nada.
        Assert.Equal("preparando", await Estado(await ca.PostAsync(U(reintentar), null)));
        Assert.Equal(1, await Escenario.Escalar<long>(trabajos, new { tramite }));

        // El worker falla (Typst, archivos o la llave): ya no es «preparando».
        await Escenario.Sql(
            "UPDATE auditoria.cola_trabajo SET intentos = 1, ultimo_error = 'typst falló', ejecutar_en = now() + interval '2 minutes' WHERE tipo = 'emitir_acuse' AND (payload->>'tramite_id')::bigint = @tramite",
            new { tramite });
        Assert.Equal("fallido", await Estado(await ca.GetAsync(U(estado))));

        // Reintentar encola otro intento una sola vez.
        Assert.Equal("preparando", await Estado(await ca.PostAsync(U(reintentar), null)));
        Assert.Equal("preparando", await Estado(await ca.PostAsync(U(reintentar), null)));
        Assert.Equal(2, await Escenario.Escalar<long>(trabajos, new { tramite }));

        // El nuevo intento lo emite: listo, y el PDF se descarga.
        await (await EmisorDelSistema()).Emitir(new TramiteId(tramite));
        Assert.Equal("listo", await Estado(await ca.GetAsync(U(estado))));
        Assert.Equal(HttpStatusCode.OK, (await ca.GetAsync(U($"/api/v1/tramites/{folio}/acuse/pdf"))).StatusCode);
    }

    /// <summary>El worker con la llave del sistema: la de un Director, como en la primera prueba.</summary>
    private async Task<EmisorAcuses> EmisorDelSistema()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        var (_, dir) = await Escenario.ClienteCon(api, Rol.Director);
        var correo = await Escenario.Escalar<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var ruta = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(dueno, ruta, kid, correo!, TextWriter.Null);
        var firmador = LlaveLocal.DesdeArchivo(ruta, kid);
        File.Delete(ruta);
        return new EmisorAcuses(
            api.Services.GetRequiredService<PgSistema>(), firmador, api.Services.GetRequiredService<IArchivos>(),
            new Typst(NullLogger<Typst>.Instance), api.Services.GetRequiredService<Configuracion>(), NullLogger<EmisorAcuses>.Instance);
    }
}
