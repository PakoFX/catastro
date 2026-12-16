using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Microsoft.Extensions.DependencyInjection;

namespace Catastro.Api.Tests.Integracion;

/// <summary>Portadas de crates/api/tests/{tramites,expediente}.rs: la API completa contra PostGIS.</summary>
[Trait("Category", "Integracion")]
public sealed class TramitesPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n% prueba\n"u8.ToArray();

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private static async Task<(HttpStatusCode, JsonElement)> Post(HttpClient http, string ruta, object? cuerpo = null) =>
        await Leer(await http.PostAsync(U(ruta), cuerpo is null ? null : JsonContent.Create(cuerpo)));

    private static async Task<(HttpStatusCode, JsonElement)> Get(HttpClient http, string ruta) =>
        await Leer(await http.GetAsync(U(ruta)));

    private static async Task<(HttpStatusCode, JsonElement)> Subir(HttpClient http, string folio, string tipo, byte[] datos)
    {
        using var form = new MultipartFormDataContent("XLIMITEX")
        {
            { new StringContent(tipo), "tipo" },
        };
        var archivo = new ByteArrayContent(datos);
        archivo.Headers.ContentType = new("application/pdf");
        form.Add(archivo, "archivo", "doc.pdf");
        return await Leer(await http.PostAsync(U($"/api/v1/tramites/{folio}/documentos"), form));
    }

    private static string? Texto(JsonElement e, string campo) => e.TryGetProperty(campo, out var v) ? v.GetString() : null;

    private static JsonElement Documento(JsonElement t, string clave) =>
        t.GetProperty("requisitos").EnumerateArray().First(r => r.GetProperty("clave").GetString() == clave).GetProperty("documento");

    private async Task<(HttpClient Http, PersonaId Persona)> Ciudadano()
    {
        var (http, u) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        return (http, await Escenario.PersonaDe(u));
    }

    /// <summary>
    /// RF-CTA-16: primero se valida la identidad y después se tramita. Sin validarla, la cuenta ciudadana no inicia
    /// trámites ni ve los suyos ni sus predios (403); validada, sí.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_16_SinValidarLaIdentidadNoSeTramita()
    {
        var (http, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(usuario));
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = false WHERE usuario_id = @u", new { u = usuario.Valor });

        var (estado, problema) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Forbidden, estado);
        Assert.Contains("valida tu identidad", problema.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(http, "/api/v1/tramites/mios")).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(http, "/api/v1/predios/mios")).Item1);
        Assert.Equal(0L, await Escenario.Escalar<long>("SELECT count(*) FROM tramites.tramite WHERE solicitante_id = @u", new { u = usuario.Valor }));

        // Un Gestor valida sus documentos: ya ve sus predios y trámites y puede iniciar uno.
        await Escenario.Sql("UPDATE seguridad.usuario SET identidad_probada = true WHERE usuario_id = @u", new { u = usuario.Valor });
        Assert.Equal(HttpStatusCode.Created, (await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio })).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Get(http, "/api/v1/tramites/mios")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Get(http, "/api/v1/predios/mios")).Item1);
    }

    /// <summary>
    /// #986 (RF-DOC-01, RF-DOC-04, RF-DOC-08): la INE se entrega al crear la cuenta; ningún trámite la pide, ni la acepta,
    /// ni la puede pedir el Gestor o volver a exigir el Administrador.
    /// </summary>
    [Fact]
    public async Task Doc_986_NingunTramitePideLaIne()
    {
        var (ca, u) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(u));
        await Escenario.Sql(
            """
            INSERT INTO seguridad.validacion_identidad (usuario_id, estado) VALUES (@u, 'validada') ON CONFLICT (usuario_id) DO UPDATE SET estado = 'validada';
            INSERT INTO seguridad.documento_identidad (usuario_id, clave, storage_key, sha256, mime, bytes)
            VALUES (@u, 'INE', @llave, @sha, 'application/pdf', @bytes);
            """,
            new { u = u.Valor, llave = $"identidad/pruebas/{Guid.CreateVersion7():N}.pdf", sha = System.Security.Cryptography.SHA256.HashData(Pdf), bytes = Pdf.Length });

        foreach (var tipo in new[] { "cedula", "no_adeudo" })
        {
            var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo, predio });
            Assert.Equal(HttpStatusCode.Created, e);
            var folio = Texto(t, "folio")!;
            Assert.DoesNotContain(t.GetProperty("requisitos").EnumerateArray(), r => Texto(r, "clave") == "INE");
            // Tampoco se copia la de «Mi identidad» ni se acepta otra.
            Assert.Equal(0L, await Escenario.Escalar<long>(
                "SELECT count(*) FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir(ca, folio, "INE", Pdf)).Item1);
            await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE folio = @folio", new { folio });
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await Post(ges, $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave = "INE", motivo = "Falta la INE" })).Item1);
        }
        foreach (var tipo in new[] { "cedula", "no_adeudo", "alta", "cambio_propietario", "fusion", "subdivision", "baja" })
        {
            var (_, ficha) = await Get(ca, $"/api/v1/tramites/requisitos?tipo={tipo}");
            Assert.DoesNotContain(ficha.EnumerateArray(), r => Texto(r, "nombre")!.Contains("INE", StringComparison.Ordinal));
        }

        var administrador = await Escenario.Usuario(Rol.Administrador);
        using var adm = api.CreateClient(new() { HandleCookies = false });
        adm.DefaultRequestHeaders.Add("Cookie", $"{Catastro.Api.Sesiones.Sesion.Cookie}={await Escenario.Sesion(administrador, Rol.Administrador)}");
        await adm.PutAsync(U("/api/v1/catalogos/requisito_tramite"), JsonContent.Create(new { tipo_tramite = "cedula", documento = "INE", obligatorio = true }));
        Assert.Equal(0L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM catalogo.requisito_tramite JOIN catalogo.tipo_documento USING (tipo_documento_id) WHERE clave = 'INE'", new { }));
    }

    /// <summary>
    /// #986 (ERS §8.1): la constancia de una persona física no lleva documentos, así que al enviarla pasa sola a pago (o a
    /// firma si el predio es exento). Pasa por «en revisión», y la de una persona moral sí espera al Gestor.
    /// </summary>
    [Theory]
    [InlineData(false, "por_pagar")]
    [InlineData(true, "por_autorizar")]
    public async Task Doc_986_LaConstanciaSinDocumentosPasaSolaAPago(bool exento, string queda)
    {
        var (ca, a) = await Ciudadano();
        var (dir, uDir) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(uDir);
        var (predioId, predio) = await Escenario.Predio(a);
        await Escenario.AsignarClave(predioId);
        if (exento)
        {
            await Escenario.Sql("UPDATE cartografia.predio SET tipo_registro = 'ejido' WHERE predio_id = @predioId", new { predioId });
        }
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        var folio = Texto(t, "folio")!;
        // RF-TRA-12: sin aceptarla no se envía.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, $"/api/v1/tramites/{folio}/enviar-revision")).Item1);
        await Aceptar(folio);

        t = await Escenario.EnviarARevision(ca, folio, queda);
        Assert.Equal([("recibido", "en_revision"), ("en_revision", queda)],
            t.GetProperty("eventos").EnumerateArray().Skip(1).Select(x => (Texto(x, "de")!, Texto(x, "a")!)).ToArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, $"/api/v1/tramites/{folio}/enviar-revision")).Item1);
        if (exento)
        {
            var (e, firmada) = await Post(dir, $"/api/v1/tramites/{folio}/firmar");
            Assert.True(e == HttpStatusCode.OK, firmada.ToString());
        }
    }

    /// <summary>#986: con documentos por revisar, la constancia sigue esperando al Gestor.</summary>
    [Fact]
    public async Task Doc_986_LaConstanciaConDocumentosEsperaAlGestor()
    {
        var (mor, m) = await Escenario.ClienteCon(api, Rol.Moral);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(m));
        var (_, t) = await Post(mor, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        var folio = Texto(t, "folio")!;
        Assert.Equal(HttpStatusCode.OK, (await Subir(mor, folio, "CARTA_PODER", Pdf)).Item1);
        await Aceptar(folio);
        await Escenario.EnviarARevision(mor, folio);
    }

    private static Task Aceptar(string folio) => Escenario.Sql(
        "INSERT INTO tramites.aceptacion (tramite_id, codigo_hash, vence, envios, aceptada_en) SELECT tramite_id, '\\x00', now(), 1, now() FROM tramites.tramite WHERE folio = @folio",
        new { folio });

    /// <summary>
    /// #918 (RF-DOC-08): lo ya entregado no se vuelve a pedir. La escritura aprobada en un trámite anterior del mismo
    /// solicitante y predio entra sola al nuevo (dice de qué folio salió y el Gestor la revisa otra vez); una rechazada,
    /// no. A la persona moral validada, el acta constitutiva y el poder de «Mi identidad» le llegan al expediente.
    /// </summary>
    [Fact]
    public async Task Rf_Doc_08_918_LoYaEntregadoNoSeVuelveAPedir()
    {
        var (http, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(usuario);
        var (_, predio) = await Escenario.Predio(persona);
        async Task<string> Escritura(string folio, string estado)
        {
            var llave = $"tramites/pruebas/{Guid.CreateVersion7():N}.pdf";
            await Escenario.Sql(
                """
                INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, estado, motivo_rechazo, revisado_por)
                SELECT t.tramite_id, td.tipo_documento_id, @llave, @sha, 'application/pdf', @bytes, @estado::catalogo.estado_documento,
                       CASE WHEN @estado = 'rechazado' THEN 'No se lee' END, CASE WHEN @estado = 'aprobado_manual' THEN t.solicitante_id END
                  FROM tramites.tramite t, catalogo.tipo_documento td WHERE t.folio = @folio AND td.clave = 'ESCRITURA';
                UPDATE tramites.tramite SET estado = 'emitido' WHERE folio = @folio;
                """,
                new { folio, llave, estado, sha = System.Security.Cryptography.SHA256.HashData(Pdf), bytes = Pdf.Length });
            return llave;
        }

        // Primera cédula: sube la escritura y se aprueba.
        var (_, primera) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio1 = Texto(primera, "folio")!;
        var llave = await Escritura(folio1, "aprobado_manual");
        Assert.Equal(JsonValueKind.Null, Documento(primera, "ESCRITURA").ValueKind);

        // Segunda cédula del mismo predio: la escritura ya viene, con su origen, y el Gestor la revisa de nuevo.
        var (creada, segunda) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, creada);
        var escritura = Documento(segunda, "ESCRITURA");
        Assert.Equal((folio1, "pendiente", false), (Texto(escritura, "tomado_de"), Texto(escritura, "estado"), escritura.GetProperty("de_mi_identidad").GetBoolean()));
        Assert.Equal(llave, await Escenario.Escalar<string>("SELECT storage_key FROM tramites.documento WHERE documento_id = @id", new { id = escritura.GetProperty("id").GetInt64() }));

        // Si se rechazó, no se reutiliza: hay que subirla.
        var (_, otro) = await Escenario.Predio(persona);
        var (_, a) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio = otro });
        await Escritura(Texto(a, "folio")!, "rechazado");
        var (_, b) = await Post(http, "/api/v1/tramites", new { tipo = "cedula", predio = otro });
        Assert.Equal(JsonValueKind.Null, Documento(b, "ESCRITURA").ValueKind);

        // Persona moral validada: el acta y el poder de «Mi identidad» ya están en el expediente.
        var (mor, representante) = await Escenario.ClienteCon(api, Rol.Moral);
        var empresa = new PersonaId(await Escenario.Escalar<long>(
            """
            INSERT INTO padron.persona (tipo_persona, razon_social, rfc, representante_id)
            SELECT 'moral', 'EMPRESA 918 SA', @rfc, persona_id FROM seguridad.usuario WHERE usuario_id = @u
            RETURNING persona_id
            """,
            new { rfc = Escenario.RfcMoralUnico(), u = representante.Valor }));
        var (_, predioEmpresa) = await Escenario.Predio(empresa);
        // El representante ve el predio de la empresa (vinculado).
        await Escenario.Sql(
            """
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
            SELECT u.persona_id, p.predio_id, @empresa, 'curp' FROM seguridad.usuario u, cartografia.predio p
             WHERE u.usuario_id = @u AND p.uuid_publico = @predio
            """,
            new { u = representante.Valor, empresa = empresa.Valor, predio = predioEmpresa });
        foreach (var clave in new[] { "ACTA_CONSTITUTIVA", "PODER" })
        {
            await Escenario.Sql(
                """
                INSERT INTO seguridad.documento_identidad (usuario_id, clave, storage_key, sha256, mime, bytes)
                VALUES (@u, @clave, @llave, @sha, 'application/pdf', @bytes)
                """,
                new { u = representante.Valor, clave, llave = $"identidad/pruebas/{Guid.CreateVersion7():N}.pdf", sha = System.Security.Cryptography.SHA256.HashData(Pdf), bytes = Pdf.Length });
        }
        await Escenario.Sql(
            "INSERT INTO seguridad.validacion_identidad (usuario_id, estado) VALUES (@u, 'validada') ON CONFLICT (usuario_id) DO UPDATE SET estado = 'validada'",
            new { u = representante.Valor });
        var (creadaMoral, cedulaMoral) = await Post(mor, "/api/v1/tramites", new { tipo = "cedula", predio = predioEmpresa });
        Assert.True(creadaMoral == HttpStatusCode.Created, cedulaMoral.ToString());
        Assert.True(Documento(cedulaMoral, "ACTA_CONSTITUTIVA").GetProperty("de_mi_identidad").GetBoolean());
        Assert.True(Documento(cedulaMoral, "PODER").GetProperty("de_mi_identidad").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Documento(cedulaMoral, "ESCRITURA").ValueKind);
    }

    [Fact]
    public async Task Rf_Tra_01_SolicitarCedulaYSeguirla()
    {
        var (ca, a) = await Ciudadano();
        var (cb, b) = await Ciudadano();
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, pa) = await Escenario.Predio(a);
        var (_, pb) = await Escenario.Predio(b);

        // Predio ajeno: 404, no 403 (no revela que existe).
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pb })).Item1);
        // En línea solo cédula y no adeudo.
        var (e, j) = await Post(ca, "/api/v1/tramites", new { tipo = "fusion", predio = pa });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal(JsonValueKind.String, j.GetProperty("campos").GetProperty("tipo").ValueKind);

        var (e2, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa });
        Assert.Equal(HttpStatusCode.Created, e2);
        var folio = t.GetProperty("folio").GetString()!;
        Assert.StartsWith("CAT-", folio, StringComparison.Ordinal);
        Assert.Equal("recibido", t.GetProperty("estado").GetString());
        Assert.Equal(pa, t.GetProperty("predio_uuid").GetGuid());
        Assert.Equal(1, t.GetProperty("eventos").GetArrayLength());
        var claves = t.GetProperty("requisitos").EnumerateArray().Select(r => r.GetProperty("clave").GetString()).ToList();
        Assert.Equal(["ESCRITURA"], claves); // persona física; la INE ya la tiene la cuenta (#986)
        // 15 días hábiles son al menos 19 naturales (desde domingo), contados desde la fecha de Coatzacoalcos (UTC−6).
        // La prueba de Rust exigía 20 desde la fecha UTC y fallaba los domingos.
        var limite = DateOnly.Parse(t.GetProperty("fecha_limite").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var hoyLocal = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        Assert.True(limite.DayNumber - hoyLocal.DayNumber >= 19, $"límite {limite} desde {hoyLocal}");
        // Fechas en UTC con Z, como Rust.
        Assert.EndsWith("Z", t.GetProperty("fecha_solicitud").GetString(), StringComparison.Ordinal);

        // Otro igual mientras sigue abierto: 409. No adeudo sí se puede.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa })).Item1);
        Assert.Equal(HttpStatusCode.Created, (await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio = pa })).Item1);

        // Mis trámites: solo los míos.
        Assert.Equal(2, (await Get(ca, "/api/v1/tramites/mios")).Item2.GetProperty("total").GetInt64());
        Assert.Equal(0, (await Get(cb, "/api/v1/tramites/mios")).Item2.GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cb, $"/api/v1/tramites/{folio}")).Item1);

        // Ventanilla: bandeja (con filtro) y detalle; el ciudadano no ve la bandeja.
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ca, "/api/v1/tramites")).Item1);
        var (e3, bandeja) = await Get(ven, "/api/v1/tramites?tipo=cedula&estado=recibido&por_pagina=100");
        Assert.Equal(HttpStatusCode.OK, e3);
        Assert.Contains(bandeja.GetProperty("elementos").EnumerateArray(), x => x.GetProperty("folio").GetString() == folio);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(ven, "/api/v1/tramites?estado=inventado")).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(ven, "/api/v1/tramites?por_pagina=500")).Item1);

        // Ventanilla no cancela; el solicitante sí, una vez.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ven, $"/api/v1/tramites/{folio}/cancelar")).Item1);
        var (e4, c) = await Post(ca, $"/api/v1/tramites/{folio}/cancelar");
        Assert.Equal((HttpStatusCode.OK, "cancelado"), (e4, c.GetProperty("estado").GetString()));
        Assert.Equal(2, c.GetProperty("eventos").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, $"/api/v1/tramites/{folio}/cancelar")).Item1);
        // Cancelado ya no bloquea uno nuevo.
        Assert.Equal(HttpStatusCode.Created, (await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa })).Item1);
    }

    /// <summary>
    /// #634: si el predio cambia de dueño, la cédula de quien ya no lo tiene se cancela en cuanto intenta subir, enviar o
    /// pagar, y responde 404 como cualquier predio ajeno. Lo ya pagado no se cancela solo.
    /// </summary>
    [Fact]
    public async Task Tramite_634_SinAccesoAlPredioSeCancela()
    {
        var (ca, a) = await Ciudadano();
        var (cb, b) = await Ciudadano();
        var (predio, pa) = await Escenario.Predio(a);
        static string Folio(JsonElement t) => t.GetProperty("folio").GetString()!;
        var (_, cedula) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa });
        var (_, constancia) = await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio = pa });
        var (_, otra) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = (await Escenario.Predio(a)).Uuid });
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @f", new { f = Folio(constancia) });
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, Folio(cedula), "ESCRITURA", Pdf)).Item1);

        // Se autoriza el cambio de propietario: a deja de ser dueño y b lo es. El otro predio sigue siendo de a.
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET vigencia = daterange(catalogo.hoy() - 30, catalogo.hoy()) WHERE predio_id = @predio;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@b, @predio, 'propietario', 100);
            """,
            new { predio, b = b.Valor });
        static Task<string> Estado(JsonElement t) => Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @f", new { f = Folio(t) });

        Assert.Equal(HttpStatusCode.NotFound, (await Subir(ca, Folio(cedula), "ESCRITURA", Pdf)).Item1);
        Assert.Equal("cancelado", await Estado(cedula));
        Assert.Equal("Quien lo pidió ya no tiene acceso al predio", await Escenario.Escalar<string>(
            "SELECT e.motivo FROM tramites.tramite_evento e JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @f ORDER BY e.evento_id DESC LIMIT 1",
            new { f = Folio(cedula) }));
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @f", new { f = Folio(cedula) }));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ca, $"/api/v1/tramites/{Folio(cedula)}/enviar-revision")).Item1);

        // La constancia por pagar no se cobra.
        using (var req = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{Folio(constancia)}/pagos")) { Content = JsonContent.Create(new { metodo = "bank_account" }) })
        {
            req.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            Assert.Equal(HttpStatusCode.NotFound, (await ca.SendAsync(req)).StatusCode);
        }
        Assert.Equal("cancelado", await Estado(constancia));
        Assert.Equal(0L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @f", new { f = Folio(constancia) }));

        // Lo de su otro predio sigue, y el nuevo dueño pide su cédula.
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, Folio(otra), "ESCRITURA", Pdf)).Item1);
        Assert.Equal("recibido", await Estado(otra));
        Assert.Equal(HttpStatusCode.Created, (await Post(cb, "/api/v1/tramites", new { tipo = "cedula", predio = pa })).Item1);
    }

    /// <summary>
    /// #634: ya pagado no se cancela solo (el dinero entró); responde 404 y lo resuelve el personal.
    /// </summary>
    [Fact]
    public async Task Tramite_634_PagadoNoSeCancelaSolo()
    {
        var (ca, a) = await Ciudadano();
        var (predio, pa) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'observaciones' WHERE folio = @folio", new { folio });
        await Escenario.Sql("UPDATE padron.propietario_predio SET vigencia = daterange(catalogo.hoy() - 30, catalogo.hoy()) WHERE predio_id = @predio", new { predio });
        Assert.Equal(HttpStatusCode.NotFound, (await Subir(ca, folio, "INE", Pdf)).Item1);
        Assert.Equal("cancelado", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));

        var (_, t2) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = (await Escenario.Predio(a)).Uuid });
        var folio2 = t2.GetProperty("folio").GetString()!;
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'pagado' WHERE folio = @folio2;
            UPDATE padron.propietario_predio SET vigencia = daterange(catalogo.hoy() - 30, catalogo.hoy())
             WHERE predio_id = (SELECT predio_id FROM tramites.tramite_predio JOIN tramites.tramite USING (tramite_id) WHERE folio = @folio2);
            """,
            new { folio2 });
        Assert.Equal(HttpStatusCode.NotFound, (await Post(ca, $"/api/v1/tramites/{folio2}/enviar-revision")).Item1);
        Assert.Equal("pagado", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio2", new { folio2 }));
    }

    /// <summary>
    /// #762: si el trámite por pagar se cancela porque quien lo pidió perdió el acceso al predio, su orden de pago
    /// expira: la CLABE SPEI o la referencia de tienda que ya tenía deja de cobrarse.
    /// </summary>
    [Fact]
    public async Task Tramite_762_SinAccesoAlPredioExpiraLaOrden()
    {
        var (ca, a) = await Ciudadano();
        var (predio, pa) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio = pa });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'por_pagar' WHERE folio = @folio;
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado)
            SELECT tramite_id, @orden, 250.00, now() + interval '72 hours', 'pendiente' FROM tramites.tramite WHERE folio = @folio;
            UPDATE padron.propietario_predio SET vigencia = daterange(catalogo.hoy() - 30, catalogo.hoy()) WHERE predio_id = @predio;
            """,
            new { folio, predio, orden = $"CAT-762-{Guid.CreateVersion7():N}" });

        using (var req = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos")) { Content = JsonContent.Create(new { metodo = "bank_account" }) })
        {
            req.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            Assert.Equal(HttpStatusCode.NotFound, (await ca.SendAsync(req)).StatusCode);
        }
        Assert.Equal("cancelado", await Escenario.Escalar<string>("SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));
        Assert.Equal("expirada", await Escenario.Escalar<string>(
            "SELECT o.estado::text FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }));
    }

    /// <summary>RF-DOC-06: la escritura solo se aprueba si nombra al titular del trámite; si no, se bloquea con el motivo.</summary>
    [Fact]
    public async Task Rf_Doc_06_EscrituraSeCotejaConElTitular()
    {
        var (ca, a) = await Ciudadano();
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(a);
        // La constancia de no adeudo no pide escritura; la cédula sí.
        {
            var (ec, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
            Assert.True(ec == HttpStatusCode.Created, t.ToString());
            var folio = t.GetProperty("folio").GetString()!;
            await Escenario.ConIne(folio);
            foreach (var clave in new[] { "INE", "ESCRITURA" })
            {
                var (es, s) = await Subir(ca, folio, clave, Pdf);
                Assert.True(es == HttpStatusCode.OK, s.ToString());
                t = s;
            }
            t = await Escenario.EnviarARevision(ca, folio);
            var titular = Texto(t, "titular")!;
            // Como vendría en la escritura: al revés, en mayúsculas y con coma.
            var palabras = titular.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var comoEnEscritura = string.Join(' ', palabras.Skip(1)).ToUpperInvariant() + ", " + palabras[0].ToUpperInvariant();
            string Revision(string clave) => $"/api/v1/tramites/{folio}/documentos/{Documento(t, clave).GetProperty("id").GetInt64()}/revision";

            // La INE no se coteja aquí.
            Assert.Equal(HttpStatusCode.OK, (await Post(ven, Revision("INE"), new { aprobar = true })).Item1);
            // Sin nombre o con otro titular: 422 con el motivo, y la escritura sigue en revisión.
            var (e1, r1) = await Post(ven, Revision("ESCRITURA"), new { aprobar = true });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, e1);
            Assert.Contains("titular", r1.ToString(), StringComparison.Ordinal);
            var (e2, r2) = await Post(ven, Revision("ESCRITURA"), new { aprobar = true, titular_documento = "Persona Que No Es Titular" });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
            Assert.Contains("no coincide", r2.ToString(), StringComparison.Ordinal);
            (_, t) = await Get(ca, $"/api/v1/tramites/{folio}");
            Assert.Equal("en_revision_manual", Documento(t, "ESCRITURA").GetProperty("estado").GetString());
            // El mismo nombre en otro orden y mayúsculas: se aprueba.
            var (e3, r3) = await Post(ven, Revision("ESCRITURA"), new { aprobar = true, titular_documento = comoEnEscritura });
            Assert.True(e3 == HttpStatusCode.OK, r3.ToString());
            Assert.Equal("aprobado_manual", Documento(r3, "ESCRITURA").GetProperty("estado").GetString());
        }
    }

    /// <summary>
    /// #675: aprobado todo con el nombre correcto, pero falta un obligatorio que se pidió después del envío: el trámite
    /// pasa a «con observaciones» con el faltante en el motivo, en lugar de trabarse en «El motivo es obligatorio».
    /// </summary>
    [Fact]
    public async Task Doc_675_SinRechazosPeroConFaltanteVaAObservaciones()
    {
        var (ca, a) = await Ciudadano();
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(a);
        var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        foreach (var clave in new[] { "INE", "ESCRITURA" })
        {
            Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, clave, Pdf)).Item1);
        }
        t = await Escenario.EnviarARevision(ca, folio);
        // Ya enviado, el expediente pide otro obligatorio (como cuando el Administrador agrega un requisito).
        await Escenario.Sql(
            """
            INSERT INTO tramites.documento_solicitado (tramite_id, tipo_documento_id, motivo, pedido_por)
            SELECT t.tramite_id, d.tipo_documento_id, 'Requisito agregado después', t.solicitante_id
              FROM tramites.tramite t, catalogo.tipo_documento d
             WHERE t.folio = @folio AND d.clave = 'CARTA_PODER'
            """,
            new { folio });
        string Revision(string clave) => $"/api/v1/tramites/{folio}/documentos/{Documento(t, clave).GetProperty("id").GetInt64()}/revision";

        Assert.Equal(HttpStatusCode.OK, (await Post(ven, Revision("INE"), new { aprobar = true })).Item1);
        var (er, r) = await Post(ven, Revision("ESCRITURA"), new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.True(er == HttpStatusCode.OK, r.ToString());
        // #1049: con todo revisado sigue en revisión hasta que el Gestor manda las observaciones.
        Assert.Equal("en_revision", r.GetProperty("estado").GetString());
        r = await Escenario.EnviarObservaciones(ven, folio);
        var motivo = Texto(r.GetProperty("eventos").EnumerateArray().Last(), "motivo");
        Assert.NotNull(motivo);
        Assert.Contains("falta entregarlo", motivo, StringComparison.Ordinal);
        Assert.DoesNotContain("CARTA_PODER", motivo, StringComparison.Ordinal);
    }

    /// <summary>Una cédula con la INE y la escritura entregadas y enviada a revisión.</summary>
    private async Task<(HttpClient Ciudadano, string Folio, JsonElement Tramite)> CedulaEnRevision()
    {
        var (ca, a) = await Ciudadano();
        var (_, predio) = await Escenario.Predio(a);
        var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        foreach (var clave in new[] { "INE", "ESCRITURA" })
        {
            Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, clave, Pdf)).Item1);
        }
        return (ca, folio, await Escenario.EnviarARevision(ca, folio));
    }

    /// <summary>#766: un documento aprobado por error se rechaza con su motivo mientras el trámite siga en revisión.</summary>
    [Fact]
    public async Task Doc_766_LoAprobadoSeRechazaMientrasSigaEnRevision()
    {
        var (_, folio, t) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        string Revision(string clave) => $"/api/v1/tramites/{folio}/documentos/{Documento(t, clave).GetProperty("id").GetInt64()}/revision";

        Assert.Equal(HttpStatusCode.OK, (await Post(ges, Revision("INE"), new { aprobar = true })).Item1);
        // Aprobarlo otra vez sigue siendo un conflicto; rechazarlo sin motivo, no.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, Revision("INE"), new { aprobar = true })).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, Revision("INE"), new { aprobar = false, motivo = " " })).Item1);
        // #876: el motivo tiene tope, como los demás motivos del caso.
        var (largo, pLargo) = await Post(ges, Revision("INE"), new { aprobar = false, motivo = new string('a', 3000) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, largo);
        Assert.True(pLargo.GetProperty("campos").TryGetProperty("motivo", out _), pLargo.ToString());
        var (er, r) = await Post(ges, Revision("INE"), new { aprobar = false, motivo = "La copia no se lee" });
        Assert.True(er == HttpStatusCode.OK, r.ToString());
        Assert.Equal("rechazado", Texto(Documento(r, "INE"), "estado"));
        Assert.Equal("en_revision", Texto(r, "estado"));

        // #1049: revisado lo demás, sigue en revisión: el Gestor todavía puede rechazar lo que ya aprobó.
        var (ee, r2) = await Post(ges, Revision("ESCRITURA"), new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.True(ee == HttpStatusCode.OK, r2.ToString());
        Assert.Equal("en_revision", Texto(r2, "estado"));
        var (ec, r3) = await Post(ges, Revision("ESCRITURA"), new { aprobar = false, motivo = "Falta la última hoja" });
        Assert.True(ec == HttpStatusCode.OK, r3.ToString());
        Assert.Equal("en_revision", Texto(r3, "estado"));

        // Las dos observaciones van juntas; ya en observaciones no se revisa nada.
        var o = await Escenario.EnviarObservaciones(ges, folio);
        var motivo = Texto(o.GetProperty("eventos").EnumerateArray().Last(), "motivo");
        Assert.Contains("La copia no se lee", motivo, StringComparison.Ordinal);
        Assert.Contains("Falta la última hoja", motivo, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, Revision("ESCRITURA"), new { aprobar = false, motivo = "Me equivoqué" })).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{folio}/enviar-observaciones")).Item1);
    }

    /// <summary>
    /// #859: un rechazo hecho por error se deshace mientras el trámite siga en revisión; el documento vuelve a revisión,
    /// se aprueba y el trámite sigue su camino. Con el trámite en observaciones ya no se deshace (409).
    /// </summary>
    [Fact]
    public async Task Doc_859_ElRechazoPorErrorSeDeshaceMientrasSigaEnRevision()
    {
        var (ca, folio, t) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var ine = Documento(t, "INE").GetProperty("id").GetInt64();
        var escritura = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        string Revision(long id) => $"/api/v1/tramites/{folio}/documentos/{id}/revision";
        string Deshacer(long id) => $"/api/v1/tramites/{folio}/documentos/{id}/deshacer-rechazo";

        // Sin rechazo no hay nada que deshacer; el solicitante no deshace nada.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, Deshacer(ine))).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, Revision(ine), new { aprobar = false, motivo = "La copia no se lee" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ca, Deshacer(ine))).Item1);

        var (ed, d) = await Post(ges, Deshacer(ine));
        Assert.True(ed == HttpStatusCode.OK, d.ToString());
        Assert.Equal(("en_revision_manual", "en_revision"), (Texto(Documento(d, "INE"), "estado"), Texto(d, "estado")));
        var (_, revisiones) = await Get(ges, $"/api/v1/tramites/{folio}/documentos/revisiones");
        Assert.Contains(revisiones.EnumerateArray(), r => Texto(r, "resultado") == "en_revision_manual" && r.GetProperty("motivo").ValueKind == JsonValueKind.Null);

        // Se aprueba y el trámite sigue el camino normal.
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, Revision(ine), new { aprobar = true })).Item1);
        var (ea, a) = await Post(ges, Revision(escritura), new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.True(ea == HttpStatusCode.OK, a.ToString());
        Assert.NotEqual("observaciones", Texto(a, "estado"));
    }

    /// <summary>
    /// #858: cuando el solicitante vuelve a subir un documento rechazado, el Gestor lo sabe: el caso cuenta los
    /// corregidos sin revisar y el documento nuevo trae el motivo del rechazado. El solicitante no ve la cuenta.
    /// </summary>
    [Fact]
    public async Task Doc_858_ElGestorSabeQueDocumentosSeCorrigieron()
    {
        var (ca, folio, t) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        Assert.Equal(JsonValueKind.Null, Documento(t, "INE").GetProperty("anterior").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R($"/documentos/{Documento(t, "INE").GetProperty("id").GetInt64()}/revision"),
            new { aprobar = false, motivo = "La copia no se lee" })).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R($"/documentos/{Documento(t, "ESCRITURA").GetProperty("id").GetInt64()}/revision"),
            new { aprobar = true, titular_documento = Texto(t, "titular") })).Item1);
        await Escenario.EnviarObservaciones(ges, folio);
        var (_, d) = await Get(ges, R(""));
        Assert.Equal(0, d.GetProperty("corregidos").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, "INE", Pdf)).Item1);
        (_, d) = await Get(ges, R(""));
        Assert.Equal(0, d.GetProperty("corregidos").GetInt32()); // #993: todavía no lo envía
        await Escenario.EnviarARevision(ca, folio);
        (_, d) = await Get(ges, R(""));
        Assert.Equal(1, d.GetProperty("corregidos").GetInt32());
        var ine = Documento(d, "INE");
        Assert.NotEqual("rechazado", Texto(ine, "estado"));
        Assert.Equal("La copia no se lee", Texto(ine.GetProperty("anterior"), "motivo"));
        var (_, delCiudadano) = await Get(ca, R(""));
        Assert.Equal(JsonValueKind.Null, delCiudadano.GetProperty("corregidos").ValueKind);
        // La bandeja trae la misma marca.
        var curp = await Escenario.Escalar<string>(
            "SELECT pe.curp FROM tramites.tramite t JOIN padron.persona pe ON pe.persona_id = t.titular_id WHERE t.folio = @folio", new { folio });
        var (eb, bandeja) = await Get(ges, $"/api/v1/tramites?persona={curp}");
        Assert.True(eb == HttpStatusCode.OK, bandeja.ToString());
        var fila = bandeja.GetProperty("elementos").EnumerateArray().Single(x => Texto(x, "folio") == folio);
        Assert.Equal(1, fila.GetProperty("corregidos").GetInt32());

        // Revisado, ya no cuenta como pendiente; el motivo anterior se sigue viendo.
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R($"/documentos/{ine.GetProperty("id").GetInt64()}/revision"), new { aprobar = true })).Item1);
        (_, d) = await Get(ges, R(""));
        Assert.Equal(0, d.GetProperty("corregidos").GetInt32());
        Assert.Equal("La copia no se lee", Texto(Documento(d, "INE").GetProperty("anterior"), "motivo"));
    }

    /// <summary>#859: en observaciones el solicitante ya fue avisado; el rechazo ya no se deshace.</summary>
    [Fact]
    public async Task Doc_859_EnObservacionesElRechazoNoSeDeshace()
    {
        var (_, folio, t) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var ine = Documento(t, "INE").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{ine}/revision", new { aprobar = false, motivo = "La copia no se lee" })).Item1);
        var (_, o) = await Post(ges, $"/api/v1/tramites/{folio}/documentos/{Documento(t, "ESCRITURA").GetProperty("id").GetInt64()}/revision",
            new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.Equal("en_revision", Texto(o, "estado"));
        await Escenario.EnviarObservaciones(ges, folio);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{folio}/documentos/{ine}/deshacer-rechazo")).Item1);
    }

    /// <summary>
    /// #766: el documento pedido por error se retira mientras el solicitante no suba nada; sin otra cosa que corregir,
    /// el trámite vuelve a revisión.
    /// </summary>
    [Fact]
    public async Task Doc_766_LoPedidoPorErrorSeRetiraYVuelveARevision()
    {
        var (ca, folio, t) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        Task<HttpResponseMessage> Retirar(HttpClient h, string clave) => h.DeleteAsync(U(R($"/documentos-solicitados/{clave}")));

        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R($"/documentos/{Documento(t, "INE").GetProperty("id").GetInt64()}/revision"), new { aprobar = true })).Item1);
        var (ep, caso) = await Post(ges, R("/documentos-solicitados"), new { clave = "PLANO_TOPOGRAFICO", motivo = "Falta el plano" });
        Assert.True(ep == HttpStatusCode.OK, caso.ToString());
        Assert.Equal("PLANO_TOPOGRAFICO", Texto(Assert.Single(caso.GetProperty("retirables").EnumerateArray()), "clave"));
        Assert.Equal("observaciones", Texto((await Get(ges, R(""))).Item2, "estado"));

        Assert.Equal(HttpStatusCode.Forbidden, (await Retirar(ca, "PLANO_TOPOGRAFICO")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Retirar(ges, "CROQUIS")).StatusCode);
        var (er, r) = await Leer(await Retirar(ges, "plano_topografico"));
        Assert.True(er == HttpStatusCode.OK, r.ToString());
        Assert.Empty(r.GetProperty("retirables").EnumerateArray());
        var (_, d) = await Get(ges, R(""));
        Assert.Equal("en_revision", Texto(d, "estado"));
        Assert.DoesNotContain(d.GetProperty("requisitos").EnumerateArray(), x => Texto(x, "condicion") == "Falta el plano");

        // Lo que el solicitante ya subió no se retira: si no sirve, se rechaza.
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R("/documentos-solicitados"), new { clave = "PLANO_TOPOGRAFICO", motivo = "Ahora sí falta el plano" })).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf)).Item1);
        Assert.Equal(HttpStatusCode.Conflict, (await Retirar(ges, "PLANO_TOPOGRAFICO")).StatusCode);
    }

    /// <summary>
    /// #993 (RF-DOC-01, RF-CAS-02): en observaciones, lo corregido espera en «pendiente»: se cambia o se quita, y el
    /// trámite vuelve a revisión solo cuando el solicitante lo envía.
    /// </summary>
    [Fact]
    public async Task Doc_993_LoCorregidoEsperaHastaQueElSolicitanteLoEnvia()
    {
        var (ca, folio, t) = await CedulaEnRevision();
        var (cb, _) = await Ciudadano();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        static long Id(JsonElement d, string clave) => Documento(d, clave).GetProperty("id").GetInt64();
        static string? Estado(JsonElement d, string clave) => Texto(Documento(d, clave), "estado");
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, R($"/documentos/{Id(t, "INE")}/revision"), new { aprobar = false, motivo = "La copia no se lee" })).Item1);
        (_, t) = await Post(ges, R($"/documentos/{Id(t, "ESCRITURA")}/revision"), new { aprobar = false, motivo = "Falta la última hoja" });
        Assert.Equal("en_revision", Texto(t, "estado"));
        t = await Escenario.EnviarObservaciones(ges, folio);
        var rechazada = Id(t, "INE");

        // Corrige uno de los dos: no se puede enviar y dice cuál falta.
        (_, t) = await Subir(ca, folio, "INE", Pdf);
        Assert.Equal(("observaciones", "pendiente"), (Texto(t, "estado"), Estado(t, "INE")));
        var (e, p) = await Post(ca, R("/enviar-revision"));
        Assert.Equal(HttpStatusCode.Conflict, e);
        Assert.Contains("Escritura", Texto(p, "detail"), StringComparison.Ordinal);
        Assert.DoesNotContain("INE", Texto(p, "detail"), StringComparison.Ordinal);

        // Lo cambia por otro y lo quita: regresa el rechazado, que no se borra.
        var primero = Id(t, "INE");
        (_, t) = await Subir(ca, folio, "INE", Pdf);
        Assert.NotEqual(primero, Id(t, "INE"));
        (e, t) = await Leer(await ca.DeleteAsync(U(R($"/documentos/{Id(t, "INE")}"))));
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        Assert.Equal((rechazada, "rechazado"), (Id(t, "INE"), Estado(t, "INE")));
        Assert.Equal(HttpStatusCode.Conflict, (await ca.DeleteAsync(U(R($"/documentos/{rechazada}")))).StatusCode);

        // Completo, sigue en observaciones y el Gestor no lo revisa hasta que lo envía quien lo pidió.
        await Subir(ca, folio, "INE", Pdf);
        (_, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        Assert.Equal("observaciones", Texto(t, "estado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, R($"/documentos/{Id(t, "INE")}/revision"), new { aprobar = true })).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, R("/enviar-revision"))).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, R("/enviar-revision"))).Item1);
        t = await Escenario.EnviarARevision(ca, folio);
        Assert.Equal(("en_revision_manual", "en_revision_manual"), (Estado(t, "INE"), Estado(t, "ESCRITURA")));
        var ultimo = t.GetProperty("eventos").EnumerateArray().Last();
        Assert.Equal(("observaciones", "en_revision"), (Texto(ultimo, "de"), Texto(ultimo, "a")));
        Assert.Equal(HttpStatusCode.Conflict, (await ca.DeleteAsync(U(R($"/documentos/{Id(t, "INE")}")))).StatusCode);
    }

    /// <summary>#993 (#766): si el Gestor retira lo que pidió y hay una corrección sin enviar, el trámite espera a que el solicitante la mande.</summary>
    [Fact]
    public async Task Doc_993_RetirarLaPeticionNoEnviaLoQueElSolicitanteTieneSinEnviar()
    {
        var (ca, folio, _) = await CedulaEnRevision();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        string R(string s) => $"/api/v1/tramites/{folio}{s}";
        foreach (var clave in new[] { "PLANO_TOPOGRAFICO", "CROQUIS" })
        {
            await Escenario.AgregarOpcional(folio, clave);
            Assert.Equal(HttpStatusCode.OK, (await Post(ges, R("/documentos-solicitados"), new { clave, motivo = "Hace falta para revisar" })).Item1);
        }
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf)).Item1);
        Assert.Equal(HttpStatusCode.OK, (await ges.DeleteAsync(U(R("/documentos-solicitados/CROQUIS")))).StatusCode);
        var (_, t) = await Get(ca, R(""));
        Assert.Equal(("observaciones", "pendiente"), (Texto(t, "estado"), Texto(Documento(t, "PLANO_TOPOGRAFICO"), "estado")));
        t = await Escenario.EnviarARevision(ca, folio);
        Assert.Equal("en_revision_manual", Texto(Documento(t, "PLANO_TOPOGRAFICO"), "estado"));
    }

    /// <summary>#993 (DIO-5): un opcional vencido también se reemplaza antes de enviar las correcciones.</summary>
    [Fact]
    public async Task Doc_993_LoVencidoSeReemplazaAntesDeEnviar()
    {
        var (ca, folio, _) = await CedulaEnRevision();
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'observaciones' WHERE folio = @folio", new { folio });
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf)).Item1);
        await Escenario.Sql(
            "UPDATE tramites.documento d SET estado = 'vencido' FROM tramites.tramite t WHERE t.tramite_id = d.tramite_id AND t.folio = @folio AND d.estado = 'pendiente'",
            new { folio });
        var (e, p) = await Post(ca, $"/api/v1/tramites/{folio}/enviar-revision");
        Assert.Equal(HttpStatusCode.Conflict, e);
        Assert.Contains("Plano topográfico", Texto(p, "detail"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf)).Item1);
        await Escenario.EnviarARevision(ca, folio);
    }

    /// <summary>#636: un archivo vacío o de más de 15 MB dice qué tiene, no «formato no válido» ni «no se pudo leer».</summary>
    [Fact]
    public async Task Doc_636_SubidaVaciaOGrandeDiceQueTiene()
    {
        var (ca, a) = await Ciudadano();
        var (_, predio) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;

        var (e1, r1) = await Subir(ca, folio, "INE", []);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e1);
        Assert.Equal("El archivo está vacío; elige otro", r1.GetProperty("campos").GetProperty("archivo").GetString());
        var grande = new byte[30 * 1024 * 1024];
        "%PDF-1.4\n"u8.CopyTo(grande);
        var (e2, r2) = await Subir(ca, folio, "INE", grande);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        Assert.Equal("El archivo debe pesar hasta 15 MB", r2.GetProperty("campos").GetProperty("archivo").GetString());
    }

    /// <summary>
    /// #989 (RF-DOC-01, RF-MOR-04 y 05): la carta poder es solo de la persona moral que tramita. La persona física no la ve
    /// ni se la pueden pedir. Para un predio ajeno de la moral: <c>Rf_Mor_03_SeguirConPermisoDelDueno</c>.
    /// </summary>
    [Fact]
    public async Task Doc_989_LaCartaPoderSoloEsDeLaPersonaMoral()
    {
        static bool Lleva(JsonElement t) => t.GetProperty("requisitos").EnumerateArray().Any(r => Texto(r, "clave") == "CARTA_PODER");
        var (ca, a) = await Ciudadano();
        var (mor, m) = await Escenario.ClienteCon(api, Rol.Moral);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predioA) = await Escenario.Predio(a);
        var (_, predioM) = await Escenario.Predio(await Escenario.PersonaDe(m));
        string fisica = "", moral = "";
        foreach (var tipo in new[] { "no_adeudo", "cedula" })
        {
            var (ef, deFisica) = await Post(ca, "/api/v1/tramites", new { tipo, predio = predioA });
            Assert.True(ef == HttpStatusCode.Created && !Lleva(deFisica), deFisica.ToString());
            var (em, deMoral) = await Post(mor, "/api/v1/tramites", new { tipo, predio = predioM });
            Assert.True(em == HttpStatusCode.Created && Lleva(deMoral), deMoral.ToString());
            (fisica, moral) = (Texto(deFisica, "folio")!, Texto(deMoral, "folio")!);
        }

        // El Gestor se la puede pedir a la moral, no a la persona física.
        await Escenario.Sql("UPDATE tramites.tramite SET estado = 'en_revision' WHERE folio = ANY(@folios)", new { folios = new[] { fisica, moral } });
        var pedido = new { clave = "CARTA_PODER", motivo = "Acredita la representación" };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ges, $"/api/v1/tramites/{fisica}/documentos-solicitados", pedido)).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/tramites/{moral}/documentos-solicitados", pedido)).Item1);

        // Un trámite de antes del cambio conserva el requisito con el que se creó.
        await Escenario.Sql(
            "UPDATE tramites.requisito_del_tramite r SET tipo_persona = NULL FROM tramites.tramite t WHERE t.tramite_id = r.tramite_id AND t.folio = @folio",
            new { folio = fisica });
        Assert.True(Lleva((await Get(ca, $"/api/v1/tramites/{fisica}")).Item2));

        // Las fichas públicas dicen para quién es.
        foreach (var tipo in new[] { "cedula", "no_adeudo", "alta" })
        {
            var (_, ficha) = await Get(ca, $"/api/v1/tramites/requisitos?tipo={tipo}");
            Assert.Equal("moral", Texto(ficha.EnumerateArray().Single(r => Texto(r, "nombre") == "Instrumento público o carta poder notariada"), "para"));
        }
    }

    /// <summary>#636 (RF-DOC-01): las fichas públicas leen del catálogo lo que pide cada trámite, sin sesión.</summary>
    [Fact]
    public async Task Doc_636_RequisitosDelServicioSalenDelCatalogo()
    {
        using var anonimo = api.CreateClient();
        var (e, r) = await Get(anonimo, "/api/v1/tramites/requisitos?tipo=cedula");
        Assert.Equal(HttpStatusCode.OK, e);
        var nombres = r.EnumerateArray().Select(x => x.GetProperty("nombre").GetString()!).ToArray();
        // #986: la INE se entrega al crear la cuenta; ninguna ficha la pide.
        Assert.DoesNotContain(nombres, n => n.Contains("INE", StringComparison.Ordinal));
        Assert.Contains(nombres, n => n.Contains("Escritura", StringComparison.Ordinal));
        // El recibo predial lo consulta el sistema (RF-DOC-04): no se pide.
        Assert.DoesNotContain(nombres, n => n.Contains("predial", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(anonimo, "/api/v1/tramites/requisitos?tipo=nada")).Item1);
    }

    /// <summary>#636 (RF-VIN-04): en un predio en copropiedad, el trámite dice «y copropietario» como la ficha.</summary>
    [Fact]
    public async Task Doc_636_CopropiedadDiceYCopropietario()
    {
        var (ca, a) = await Ciudadano();
        var (_, b) = await Ciudadano();
        var (id, predio) = await Escenario.Predio(a);
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio SET porcentaje = 60, tipo_vinculo = 'copropietario' WHERE predio_id = @id;
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje) VALUES (@b, @id, 'copropietario', 40);
            """,
            new { id, b = b.Valor });
        var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.True(e == HttpStatusCode.Created, t.ToString());
        Assert.EndsWith(" y copropietario", Texto(t, "titular"), StringComparison.Ordinal);
        var (_, d) = await Get(ca, $"/api/v1/tramites/{t.GetProperty("folio").GetString()}");
        Assert.EndsWith(" y copropietario", Texto(d, "titular"), StringComparison.Ordinal);
    }

    /// <summary>RF-DOC-04: la cédula y la constancia no piden el recibo predial; el sistema ya consulta el predial.</summary>
    [Fact]
    public async Task Rf_Doc_04_ExpedienteNoPideReciboPredial()
    {
        var (ca, a) = await Ciudadano();
        var (_, predio) = await Escenario.Predio(a);
        foreach (var tipo in new[] { "cedula", "no_adeudo" })
        {
            var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo, predio });
            Assert.Equal(HttpStatusCode.Created, e);
            var claves = t.GetProperty("requisitos").EnumerateArray().Select(r => r.GetProperty("clave").GetString()).ToArray();
            Assert.DoesNotContain("PREDIAL", claves);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir(ca, t.GetProperty("folio").GetString()!, "PREDIAL", Pdf)).Item1);
        }
    }

    /// <summary>
    /// #635: antes de enviar el expediente, el solicitante reemplaza o quita lo que subió; queda solo el último archivo
    /// y nada llega a revisión hasta el envío. Después ya no se toca.
    /// </summary>
    [Fact]
    public async Task Doc_635_AntesDelEnvioSeReemplazaOSeQuita()
    {
        var (ca, a) = await Ciudadano();
        var (cb, _) = await Ciudadano();
        var (_, predio) = await Escenario.Predio(a);
        var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        string Ruta(long id) => $"/api/v1/tramites/{folio}/documentos/{id}";

        (_, t) = await Subir(ca, folio, "INE", Pdf);
        var primera = Documento(t, "INE").GetProperty("id").GetInt64();
        var otra = "%PDF-1.4\n% la buena\n"u8.ToArray();
        (e, t) = await Subir(ca, folio, "INE", otra);
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        var ine = Documento(t, "INE").GetProperty("id").GetInt64();
        Assert.NotEqual(primera, ine);
        Assert.Equal("pendiente", Documento(t, "INE").GetProperty("estado").GetString());
        // La primera ya no existe; el archivo que queda es el último.
        Assert.Equal(HttpStatusCode.NotFound, (await ca.GetAsync(U(Ruta(primera) + "/archivo"))).StatusCode);
        Assert.Equal(otra, await (await ca.GetAsync(U(Ruta(ine) + "/archivo"))).Content.ReadAsByteArrayAsync());

        // Quitar: solo el solicitante; otro ni lo ve.
        (_, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        var escritura = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await cb.DeleteAsync(U(Ruta(escritura)))).StatusCode);
        (e, t) = await Leer(await ca.DeleteAsync(U(Ruta(escritura))));
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        Assert.Equal(JsonValueKind.Null, Documento(t, "ESCRITURA").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.DeleteAsync(U(Ruta(escritura)))).StatusCode);

        // Al enviar, todo entra a revisión; desde ahí ya no se reemplaza ni se quita.
        (_, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        t = await Escenario.EnviarARevision(ca, folio);
        Assert.Equal("en_revision_manual", Documento(t, "INE").GetProperty("estado").GetString());
        Assert.Equal("en_revision_manual", Documento(t, "ESCRITURA").GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await ca.DeleteAsync(U(Ruta(ine)))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Subir(ca, folio, "INE", Pdf)).Item1);
    }

    [Fact]
    public async Task Rf_Doc_05_ExpedienteDePuntaAPunta()
    {
        var (ca, a) = await Ciudadano();
        var (cb, _) = await Ciudadano();
        var (ven, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(a);
        var (e, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);

        // Archivo que no es PDF/JPG/PNG, tipo que no se pide, trámite ajeno.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir(ca, folio, "INE", "MZ ejecutable"u8.ToArray())).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir(ca, folio, "ACTA_CONSTITUTIVA", Pdf)).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Subir(cb, folio, "INE", Pdf)).Item1);
        // RF-DOC-04: el recibo predial ya no se pide; el sistema lo consulta.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir(ca, folio, "PREDIAL", Pdf)).Item1);

        (e, t) = await Subir(ca, folio, "INE", Pdf);
        Assert.Equal((HttpStatusCode.OK, "recibido"), (e, t.GetProperty("estado").GetString()));
        // #635: espera el envío en «pendiente».
        Assert.Equal("pendiente", Documento(t, "INE").GetProperty("estado").GetString());
        // Ventanilla no revisa mientras falte algo.
        var ine = Documento(t, "INE").GetProperty("id").GetInt64();
        string Revision(long id) => $"/api/v1/tramites/{folio}/documentos/{id}/revision";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ven, Revision(ine), new { aprobar = true })).Item1);
        (_, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        Assert.Equal("recibido", t.GetProperty("estado").GetString()); // DIO-11: no pasa solo
        t = await Escenario.EnviarARevision(ca, folio);
        Assert.Equal("en_revision_manual", Documento(t, "INE").GetProperty("estado").GetString());
        await Escenario.Sql("UPDATE tramites.tramite SET asignado_a = @gestor WHERE folio = @folio", new { gestor = gestor.Valor, folio });
        Assert.Equal(HttpStatusCode.Conflict, (await Subir(ca, folio, "INE", Pdf)).Item1);

        // El archivo: lo ve el solicitante y ventanilla; nadie más.
        var archivo = await ven.GetAsync(U($"/api/v1/tramites/{folio}/documentos/{ine}/archivo"));
        Assert.Equal(HttpStatusCode.OK, archivo.StatusCode);
        Assert.Equal("application/pdf", archivo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Pdf, await archivo.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync(U($"/api/v1/tramites/{folio}/documentos/{ine}/archivo"))).StatusCode);

        // El ciudadano no revisa; rechazar exige motivo.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ca, Revision(ine), new { aprobar = true })).Item1);
        var escritura = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(ven, Revision(escritura), new { aprobar = false })).Item1);
        var (er, tr) = await Post(ven, Revision(ine), new { aprobar = true });
        Assert.Equal((HttpStatusCode.OK, "en_revision"), (er, tr.GetProperty("estado").GetString()));
        (_, t) = await Post(ven, Revision(escritura), new { aprobar = false, motivo = "La escritura está ilegible" });
        Assert.Equal("en_revision", t.GetProperty("estado").GetString());
        t = await Escenario.EnviarObservaciones(ven, folio);
        Assert.Equal("La escritura está ilegible", Documento(t, "ESCRITURA").GetProperty("motivo_rechazo").GetString());

        async Task<bool> HayCorreccion(HttpClient quien)
        {
            var (estado, avisos) = await Get(quien, "/api/v1/casos/avisos");
            Assert.Equal(HttpStatusCode.OK, estado);
            return avisos.EnumerateArray().Any(aviso => Texto(aviso, "folio") == folio && aviso.GetProperty("documentos_corregidos").GetBoolean());
        }
        Assert.False(await HayCorreccion(ven));

        // Corrige y lo envía: vuelve a revisión y, aprobado, queda por pagar. Mientras no lo envíe, el Gestor no recibe aviso (#993).
        (_, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        Assert.Equal("observaciones", t.GetProperty("estado").GetString());
        Assert.False(await HayCorreccion(ven));
        t = await Escenario.EnviarARevision(ca, folio);
        Assert.True(await HayCorreccion(ven));
        var (otroGestor, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        Assert.False(await HayCorreccion(otroGestor));
        var nuevo = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        Assert.NotEqual(escritura, nuevo);
        (_, t) = await Post(ven, Revision(nuevo), new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.Equal("por_pagar", t.GetProperty("estado").GetString());
        Assert.False(await HayCorreccion(ven));
        Assert.Equal(HttpStatusCode.Conflict, (await Subir(ca, folio, "CARTA_PODER", Pdf)).Item1); // por pagar ya no recibe documentos
    }

    /// <summary>
    /// DIO-11 (RF-DOC-01): subir lo obligatorio deja el trámite en «recibido»; se puede subir un opcional
    /// y el solicitante es quien lo manda a revisión.
    /// </summary>
    [Fact]
    public async Task Dio_11_ElSolicitanteEnviaARevisionYAntesPuedeSubirOpcionales()
    {
        var (ca, a) = await Ciudadano();
        var (cb, _) = await Ciudadano();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (mor, _) = await Escenario.ClienteCon(api, Rol.Moral);
        var (_, predio) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        var enviar = $"/api/v1/tramites/{folio}/enviar-revision";
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");

        // Con faltantes: 409 que dice cuáles, y sigue en «recibido».
        (_, t) = await Subir(ca, folio, "INE", Pdf);
        var (e, p) = await Post(ca, enviar);
        Assert.Equal(HttpStatusCode.Conflict, e);
        var escritura = t.GetProperty("requisitos").EnumerateArray().First(r => Texto(r, "clave") == "ESCRITURA");
        Assert.Equal($"Falta subir: {Texto(escritura, "nombre")}", Texto(p, "detail"));

        // Lo obligatorio completo no lo mueve; el opcional todavía entra.
        (e, t) = await Subir(ca, folio, "ESCRITURA", Pdf);
        Assert.Equal((HttpStatusCode.OK, "recibido"), (e, Texto(t, "estado")));
        (e, t) = await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf);
        Assert.Equal((HttpStatusCode.OK, "recibido"), (e, Texto(t, "estado")));

        // Solo quien lo solicitó: otro ciudadano u otra moral no lo ven (404); el personal no tiene el permiso (403).
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, enviar)).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(mor, enviar)).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, enviar)).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(dir, enviar)).Item1);

        t = await Escenario.EnviarARevision(ca, folio);
        var ultimo = t.GetProperty("eventos").EnumerateArray().Last();
        Assert.Equal(("recibido", "en_revision", "Solicitante"), (Texto(ultimo, "de"), Texto(ultimo, "a"), Texto(ultimo, "quien")));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ca, enviar)).Item1); // ya se envió
        // RF-CAS-05: el día hábil del reparto cuenta desde el envío, no desde la solicitud.
        Assert.True(await Escenario.Escalar<bool>(
            """
            SELECT tramites.espera_desde(t.tramite_id) = (SELECT creado_en FROM tramites.tramite_evento e
                                                           WHERE e.tramite_id = t.tramite_id AND a_estado = 'en_revision')
              FROM tramites.tramite t WHERE folio = @folio
            """,
            new { folio }));
    }

    /// <summary>
    /// DIO-12: en «en revisión» el solicitante cancela hasta una hora después de enviarlo y mientras ningún Gestor lo
    /// lleve ni haya cobros propuestos; en «recibido», siempre.
    /// </summary>
    [Fact]
    public async Task Dio_12_CancelarEnRevisionHastaUnaHoraYSinGestor()
    {
        var (ca, a) = await Ciudadano();
        var (cb, _) = await Ciudadano();
        var (ges, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);

        // Enviado hace `minutos`, sobre un predio nuevo; la solicitud es de hace tres horas.
        async Task<(string Folio, JsonElement T)> Enviado(int minutos)
        {
            var (_, predio) = await Escenario.Predio(a);
            var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
            var folio = t.GetProperty("folio").GetString()!;
            await Escenario.ConIne(folio);
            foreach (var clave in new[] { "INE", "ESCRITURA" })
            {
                Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, clave, Pdf)).Item1);
            }
            await Escenario.EnviarARevision(ca, folio);
            await Escenario.Sql(
                """
                UPDATE tramites.tramite_evento SET creado_en = now() - CASE a_estado WHEN 'recibido' THEN interval '3 hours' ELSE make_interval(mins => @minutos) END
                 WHERE tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio)
                """,
                new { minutos, folio });
            (_, t) = await Get(ca, $"/api/v1/tramites/{folio}");
            return (folio, t);
        }

        async Task NoSePuede(string folio, string motivo)
        {
            var c = (await Get(ca, $"/api/v1/tramites/{folio}")).Item2.GetProperty("cancelacion");
            Assert.False(c.GetProperty("puede").GetBoolean());
            Assert.StartsWith(motivo, Texto(c, "motivo"), StringComparison.Ordinal);
            var (e, p) = await Post(ca, $"/api/v1/tramites/{folio}/cancelar");
            Assert.Equal(HttpStatusCode.Conflict, e);
            Assert.Equal(Texto(c, "motivo"), Texto(p, "detail"));
            Assert.Equal("en_revision", Texto((await Get(ca, $"/api/v1/tramites/{folio}")).Item2, "estado"));
        }

        // A los 10 minutos: dice hasta cuándo y cancela. Ni otro ciudadano ni el Gestor pueden, y al Gestor no le sale.
        var (folio, t) = await Enviado(10);
        var cancelacion = t.GetProperty("cancelacion");
        Assert.True(cancelacion.GetProperty("puede").GetBoolean());
        Assert.Equal(t.GetProperty("eventos").EnumerateArray().Last().GetProperty("creado_en").GetDateTimeOffset().AddHours(1), cancelacion.GetProperty("hasta").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, (await Get(ges, $"/api/v1/tramites/{folio}")).Item2.GetProperty("cancelacion").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(cb, $"/api/v1/tramites/{folio}/cancelar")).Item1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ges, $"/api/v1/tramites/{folio}/cancelar")).Item1);
        var (e, cancelado) = await Post(ca, $"/api/v1/tramites/{folio}/cancelar");
        Assert.Equal((HttpStatusCode.OK, "cancelado"), (e, Texto(cancelado, "estado")));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ges, $"/api/v1/tramites/{folio}/caso/tomar")).Item1); // ya nadie lo toma

        // A los 61 minutos ya no.
        (folio, _) = await Enviado(61);
        await NoSePuede(folio, "Pasó más de una hora");

        // Tomado por un Gestor, aunque no haya pasado la hora.
        (folio, _) = await Enviado(10);
        Assert.Equal(HttpStatusCode.OK, (await Post(ges, $"/api/v1/tramites/{folio}/caso/tomar")).Item1);
        await NoSePuede(folio, "Ya lo está revisando un Gestor");

        // Con cobros propuestos, aunque el Gestor haya soltado el caso.
        (folio, _) = await Enviado(10);
        await Escenario.Sql(
            """
            INSERT INTO pagos.orden_pago (order_id, tramite_id, monto, estado, fecha_limite, propuesta_por)
            SELECT 'DIO12-' || tramite_id, tramite_id, 100, 'por_autorizar', now() + interval '3 days', @gestor FROM tramites.tramite WHERE folio = @folio
            """,
            new { folio, gestor = gestor.Valor });
        await NoSePuede(folio, "Tu trámite ya avanzó");
    }

    /// <summary>
    /// DIO-13 (RF-DOC-01, RF-DOC-04): el recibo predial no se puede pedir ni exigir; el expediente dice cómo está el
    /// predial, solo a quien puede ver el predio.
    /// </summary>
    [Fact]
    public async Task Dio_13_ElPredialSeConsultaYNoSePide()
    {
        var (ca, a) = await Ciudadano();
        var (comprador, _) = await Ciudadano();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var (predioId, predio) = await Escenario.Predio(a);
        await Escenario.AsignarClave(predioId);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        Assert.Equal("al_corriente", Texto(t, "predial"));

        // Un bimestre de este año sin pagar es adeudo; lo ven el dueño y el Gestor.
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@predioId, extract(year FROM now())::int, 1, 300, 0)",
            new { predioId });
        Assert.Equal("con_adeudo", Texto((await Get(ca, $"/api/v1/tramites/{folio}")).Item2, "predial"));
        Assert.Equal("con_adeudo", Texto((await Get(ges, $"/api/v1/tramites/{folio}")).Item2, "predial"));

        // Quien quiere comprarlo todavía no ve el predio: no se le dice si el dueño debe. El Gestor sí lo ve.
        var clave = await Escenario.Escalar<string>("SELECT clave_catastral FROM cartografia.predio WHERE predio_id = @predioId", new { predioId });
        var (e, cambio) = await Post(comprador, "/api/v1/tramites/cambio-propietario", new { clave });
        Assert.Equal(HttpStatusCode.Created, e);
        Assert.Equal(JsonValueKind.Null, cambio.GetProperty("predial").ValueKind);
        Assert.Equal("con_adeudo", Texto((await Get(ges, $"/api/v1/tramites/{Texto(cambio, "folio")}")).Item2, "predial"));

        // El Gestor no lo encuentra en «Pedir documento» ni lo puede pedir.
        foreach (var d in new[] { "INE", "ESCRITURA" })
        {
            await Subir(ca, folio, d, Pdf);
        }
        await Escenario.EnviarARevision(ca, folio);
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");
        (_, var caso) = await Post(ges, $"/api/v1/tramites/{folio}/caso/tomar");
        var pedibles = caso.GetProperty("tipos_documento").EnumerateArray().Select(d => Texto(d, "clave")).ToList();
        Assert.Equal(["PLANO_TOPOGRAFICO"], pedibles); // MIG-10: solo requisitos del trámite que faltan
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(ges, $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave = "PREDIAL", motivo = "Trae tu recibo" })).Item1);

        // El Administrador no lo puede volver requisito, y hoy ningún trámite lo pide.
        var r = await adm.PutAsync(U("/api/v1/catalogos/requisito_tramite"), JsonContent.Create(new { tipo_tramite = "cedula", documento = "PREDIAL", obligatorio = true }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal(0, await Escenario.Escalar<long>(
            "SELECT count(*) FROM catalogo.requisito_tramite JOIN catalogo.tipo_documento USING (tipo_documento_id) WHERE consulta_sistema", new { }));
    }

    /// <summary>
    /// DIO-15 (#471, RF-DOC-01): el alta ofrece el plano topográfico sin exigirlo, y el Gestor lo puede pedir y aprobar.
    /// </summary>
    [Fact]
    public async Task Dio_15_ElAltaRecibeElPlanoTopograficoSinExigirlo()
    {
        var (ca, _) = await Ciudadano();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var colonia = await Escenario.Escalar<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(330000, 2000000, 331000, 2001000, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre = $"Colonia plano {Guid.CreateVersion7():N}" });
        var (e, t) = await Post(ca, "/api/v1/tramites/alta", new { tipo_predio = "urbano", superficie_m2 = "64", colonia_id = colonia, domicilio = "Calle Prueba 12" });
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        var requisitos = t.GetProperty("requisitos").EnumerateArray().ToList();
        var plano = requisitos.Single(x => Texto(x, "clave") == "PLANO_TOPOGRAFICO");
        Assert.False(plano.GetProperty("obligatorio").GetBoolean());
        Assert.InRange(Texto(plano, "condicion")!.Length, 1, 200);
        Assert.Contains(requisitos, x => Texto(x, "clave") == "CROQUIS" && x.GetProperty("obligatorio").GetBoolean());

        // Sin el plano el expediente está completo.
        foreach (var clave in requisitos.Where(x => x.GetProperty("obligatorio").GetBoolean()).Select(x => Texto(x, "clave")!))
        {
            Assert.Equal(HttpStatusCode.OK, (await Subir(ca, folio, clave, Pdf)).Item1);
        }
        await Escenario.EnviarARevision(ca, folio);

        // El Gestor lo pide, el ciudadano lo sube y el Gestor lo aprueba.
        (_, var caso) = await Post(ges, $"/api/v1/tramites/{folio}/caso/tomar");
        Assert.Contains("PLANO_TOPOGRAFICO", caso.GetProperty("tipos_documento").EnumerateArray().Select(d => Texto(d, "clave")));
        Assert.Equal(HttpStatusCode.OK,
            (await Post(ges, $"/api/v1/tramites/{folio}/documentos-solicitados", new { clave = "PLANO_TOPOGRAFICO", motivo = "Para trazar el predio" })).Item1);
        (e, _) = await Subir(ca, folio, "PLANO_TOPOGRAFICO", Pdf);
        Assert.Equal(HttpStatusCode.OK, e);
        t = await Escenario.EnviarARevision(ca, folio);
        (e, t) = await Post(ges, $"/api/v1/tramites/{folio}/documentos/{Documento(t, "PLANO_TOPOGRAFICO").GetProperty("id").GetInt64()}/revision", new { aprobar = true });
        Assert.Equal((HttpStatusCode.OK, "aprobado_manual"), (e, Texto(Documento(t, "PLANO_TOPOGRAFICO"), "estado")));

        // Solo el alta lo pide; la fusión sigue con su croquis.
        Assert.Equal("alta:PLANO_TOPOGRAFICO,fusion:CROQUIS", await Escenario.Escalar<string>(
            """
            SELECT string_agg(r.tipo_tramite || ':' || d.clave, ',' ORDER BY r.tipo_tramite::text)
              FROM catalogo.requisito_tramite r JOIN catalogo.tipo_documento d USING (tipo_documento_id)
             WHERE d.clave = 'PLANO_TOPOGRAFICO' OR (d.clave = 'CROQUIS' AND r.tipo_tramite = 'fusion')
            """,
            new { }));
    }

    /// <summary>DIO-11 (RF-TRA-12): la constancia completa no se envía hasta aceptarla con el código.</summary>
    [Fact]
    public async Task Dio_11_LaConstanciaSinAceptarNoSeEnvia()
    {
        var (ca, a) = await Ciudadano();
        var (_, predio) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio });
        var folio = t.GetProperty("folio").GetString()!;
        var (e, p) = await Post(ca, $"/api/v1/tramites/{folio}/enviar-revision");
        Assert.Equal(HttpStatusCode.Conflict, e);
        Assert.StartsWith("Primero acepta tu solicitud", Texto(p, "detail"), StringComparison.Ordinal);
        // La moral, sin aceptar y sin su carta poder: primero se le dice que acepte, que es el primer paso.
        var (mor, m) = await Escenario.ClienteCon(api, Rol.Moral);
        var (_, predioM) = await Escenario.Predio(await Escenario.PersonaDe(m));
        var (_, tm) = await Post(mor, "/api/v1/tramites", new { tipo = "no_adeudo", predio = predioM });
        var (em, pm) = await Post(mor, $"/api/v1/tramites/{Texto(tm, "folio")}/enviar-revision");
        Assert.Equal(HttpStatusCode.Conflict, em);
        Assert.StartsWith("Primero acepta tu solicitud", Texto(pm, "detail"), StringComparison.Ordinal);
    }

    /// <summary>
    /// RF-DOC-07: un segundo Gestor revisa documentos de un caso que lleva otro sin reasignarlo;
    /// el historial guarda a cada revisor y el cambio de estado del último documento no lo bloquea el trigger.
    /// </summary>
    [Fact]
    public async Task Rf_Doc_07_DosGestoresRevisanSinCambiarResponsable()
    {
        var (ca, a) = await Ciudadano();
        var (ges1, u1) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (ges2, u2) = await Escenario.ClienteCon(api, Rol.Gestor);

        var p1 = await Escenario.PersonaDe(u1);
        var p2 = await Escenario.PersonaDe(u2);
        await Escenario.Sql(
            "UPDATE padron.persona SET nombres = 'Uno', apellido_paterno = 'Gestor', apellido_materno = NULL WHERE persona_id = @p",
            new { p = p1.Valor });
        await Escenario.Sql(
            "UPDATE padron.persona SET nombres = 'Dos', apellido_paterno = 'Gestor', apellido_materno = NULL WHERE persona_id = @p",
            new { p = p2.Valor });

        var (_, predio) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        foreach (var tipo in new[] { "INE", "ESCRITURA" })
        {
            (_, t) = await Subir(ca, folio, tipo, Pdf);
        }
        t = await Escenario.EnviarARevision(ca, folio);

        var (_, caso) = await Post(ges1, $"/api/v1/tramites/{folio}/caso/tomar");
        Assert.True(caso.GetProperty("mio").GetBoolean());

        var ine = Documento(t, "INE").GetProperty("id").GetInt64();
        var escritura = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        string Revision(long id) => $"/api/v1/tramites/{folio}/documentos/{id}/revision";

        // El primero (dueño del caso) aprueba uno; el segundo rechaza el otro.
        Assert.Equal(HttpStatusCode.OK, (await Post(ges1, Revision(ine), new { aprobar = true })).Item1);
        var (e, observado) = await Post(ges2, Revision(escritura), new { aprobar = false, motivo = "La escritura está ilegible" });
        Assert.Equal((HttpStatusCode.OK, "en_revision"), (e, observado.GetProperty("estado").GetString()));
        // #1049 (ADR-0008): el segundo también manda las observaciones sin tomar el caso.
        await Escenario.EnviarObservaciones(ges2, folio);

        // El caso sigue siendo del primero, aunque el segundo haya movido el estado.
        var (_, caso1) = await Get(ges1, $"/api/v1/tramites/{folio}/caso");
        Assert.True(caso1.GetProperty("mio").GetBoolean());
        var (_, caso2) = await Get(ges2, $"/api/v1/tramites/{folio}/caso");
        Assert.False(caso2.GetProperty("mio").GetBoolean());
        Assert.Equal("Uno Gestor", caso2.GetProperty("asignado").GetString());

        var (eh, h) = await Get(ges2, $"/api/v1/tramites/{folio}/documentos/revisiones");
        Assert.Equal(HttpStatusCode.OK, eh);
        var revisiones = h.EnumerateArray().ToArray();
        Assert.Equal(2, revisiones.Length);
        Assert.Equal(["aprobado_manual", "rechazado"],
            revisiones.Select(r => r.GetProperty("resultado").GetString()!).ToArray());
        Assert.Equal(["Uno Gestor", "Dos Gestor"],
            revisiones.Select(r => r.GetProperty("revisor").GetString()!).ToArray());
        Assert.Equal("La escritura está ilegible", revisiones[1].GetProperty("motivo").GetString());

        // Corrige el documento; el segundo Gestor cierra la revisión y el trámite avanza.
        await Subir(ca, folio, "ESCRITURA", Pdf);
        t = await Escenario.EnviarARevision(ca, folio);
        var nuevo = Documento(t, "ESCRITURA").GetProperty("id").GetInt64();
        var (ef, final) = await Post(ges2, Revision(nuevo), new { aprobar = true, titular_documento = Texto(t, "titular") });
        Assert.Equal((HttpStatusCode.OK, "por_pagar"), (ef, final.GetProperty("estado").GetString()));

        var (_, hFinal) = await Get(ges1, $"/api/v1/tramites/{folio}/documentos/revisiones");
        var todas = hFinal.EnumerateArray().ToArray();
        Assert.Equal(3, todas.Length);
        Assert.Equal("aprobado_manual", todas[2].GetProperty("resultado").GetString());
        Assert.Equal("Dos Gestor", todas[2].GetProperty("revisor").GetString());
        Assert.Equal("La escritura está ilegible", todas[1].GetProperty("motivo").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ca, $"/api/v1/tramites/{folio}/documentos/revisiones")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ges1, "/api/v1/tramites/CAT-2026-999999/documentos/revisiones")).Item1);
    }

    /// <summary>RF-PAG-08: un predio exento (ejido) no genera orden de pago: pasa directo a «por autorizar».</summary>
    [Fact]
    public async Task Rf_Pag_08_CedulaExentaVaAFirmaSinPagoTrasLaCaptura()
    {
        var (ca, a) = await Ciudadano();
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (predioId, predio) = await Escenario.Predio(a);
        await Escenario.Sql("UPDATE cartografia.predio SET tipo_registro = 'ejido' WHERE predio_id = @predioId", new { predioId });
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        await Escenario.ConIne(folio);
        foreach (var tipo in new[] { "INE", "ESCRITURA" })
        {
            (_, t) = await Subir(ca, folio, tipo, Pdf);
        }
        t = await Escenario.EnviarARevision(ca, folio);
        foreach (var clave in new[] { "INE", "ESCRITURA" })
        {
            var id = Documento(t, clave).GetProperty("id").GetInt64();
            var (e, r) = await Post(ven, $"/api/v1/tramites/{folio}/documentos/{id}/revision", new { aprobar = true, titular_documento = Texto(t, "titular") });
            Assert.Equal(HttpStatusCode.OK, e);
            t = r;
        }
        // BPMN G7: sin orden de pago, pero se queda con el Gestor hasta que captura y la envía a firma.
        Assert.Equal("en_revision", t.GetProperty("estado").GetString());
        var enviar = $"/api/v1/tramites/{folio}/enviar-a-firma";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(ven, enviar)).Item1); // sin captura
        var (_, captura) = await Get(ven, $"/api/v1/tramites/{folio}/captura");
        Assert.True(captura.GetProperty("editable").GetBoolean());
        Assert.False(captura.GetProperty("enviable").GetBoolean());
        var guardada = await ven.PutAsync(new Uri($"/api/v1/tramites/{folio}/captura", UriKind.Relative), JsonContent.Create(captura.GetProperty("datos")));
        Assert.Equal(HttpStatusCode.OK, guardada.StatusCode);
        Assert.True(JsonElement.Parse(await guardada.Content.ReadAsStringAsync()).GetProperty("enviable").GetBoolean());
        var (e2, enviada) = await Post(ven, enviar);
        Assert.Equal((HttpStatusCode.OK, "por_autorizar"), (e2, enviada.GetProperty("estado").GetString()));
        Assert.False((await Get(ven, $"/api/v1/tramites/{folio}/captura")).Item2.GetProperty("editable").GetBoolean()); // ya en firma
    }

    /// <summary>RF-TRA-07: solo el Director firma o regresa; sin llave vigente no firma; regresar exige motivo.</summary>
    [Fact]
    public async Task Rf_Tra_07_FirmarYRegresarPorAutorizar()
    {
        var (ca, a) = await Ciudadano();
        var (ven, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (dir, _) = await Escenario.ClienteCon(api, Rol.Director);
        var (_, predio) = await Escenario.Predio(a);
        var (_, t) = await Post(ca, "/api/v1/tramites", new { tipo = "cedula", predio });
        var folio = t.GetProperty("folio").GetString()!;
        // Pagada y enviada a firma (BPMN G7).
        await Escenario.Sql(
            """
            UPDATE tramites.tramite SET estado = 'por_autorizar' WHERE folio = @folio;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado) SELECT tramite_id, 'por_pagar', 'pagado' FROM tramites.tramite WHERE folio = @folio;
            """,
            new { folio });

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(ven, $"/api/v1/tramites/{folio}/firmar")).Item1);
        var (e, sinLlave) = await Post(dir, $"/api/v1/tramites/{folio}/firmar");
        Assert.Equal(HttpStatusCode.Conflict, e);
        Assert.Contains("llave", sinLlave.GetProperty("detail").GetString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(dir, $"/api/v1/tramites/{folio}/regresar", new { motivo = " " })).Item1);
        var (e2, r) = await Post(dir, $"/api/v1/tramites/{folio}/regresar", new { motivo = "La superficie no coincide" });
        Assert.Equal((HttpStatusCode.OK, "pagado"), (e2, r.GetProperty("estado").GetString())); // D2: la cédula vuelve al Gestor
        Assert.Equal("La superficie no coincide", r.GetProperty("eventos").EnumerateArray().Last().GetProperty("motivo").GetString());

        // Sin documento emitido todavía: 404 en el documento y su PDF.
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, $"/api/v1/tramites/{folio}/documento-emitido")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Get(ca, $"/api/v1/tramites/{folio}/documento-emitido/pdf")).Item1);
    }

    /// <summary>
    /// RF-TRA-02: la constancia de no adeudo comprueba los últimos 30 bimestres (5 años) al solicitar,
    /// al aprobar el expediente antes de abrir la orden de pago, al pagar y al firmar.
    /// </summary>
    [Fact]
    public async Task Rf_Tra_02_ConstanciaCompruebaAdeudo30BimestresAntesDeCobrarYFirmar()
    {
        var (ca, uCiu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var persona = await Escenario.PersonaDe(uCiu);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (dir, uDir) = await Escenario.ClienteCon(api, Rol.Director);
        await Escenario.LlaveDe(uDir);

        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var actual = (hoy.Year * 6) + ((hoy.Month - 1) / 2);
        (int Ejercicio, int Periodo) Atras(int n) => ((actual - n) / 6, ((actual - n) % 6) + 1);
        var hace4Anos = Atras(24);  // 4 años atrás: dentro de 30 bimestres, fuera de los últimos 3 años
        var prescrito = Atras(30);  // 31 bimestres contando el actual: ya prescribió

        // 1) Predio con adeudo de hace 4 años: ni siquiera puede pedir la constancia.
        var (predioDeudor, uuidDeudor) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predioDeudor);
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@p, @e, @b, 300, 0)",
            new { p = predioDeudor, e = hace4Anos.Ejercicio, b = hace4Anos.Periodo });
        var (ePedir, _) = await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio = uuidDeudor });
        Assert.Equal(HttpStatusCode.Conflict, ePedir);

        // 2) Predio al corriente (solo con un bimestre prescrito sin pagar): sí puede pedirla.
        var (predioId, uuid) = await Escenario.Predio(persona);
        await Escenario.AsignarClave(predioId);
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@p, @e, @b, 150, 0)",
            new { p = predioId, e = prescrito.Ejercicio, b = prescrito.Periodo });

        var (eCrear, t) = await Post(ca, "/api/v1/tramites", new { tipo = "no_adeudo", predio = uuid });
        Assert.Equal(HttpStatusCode.Created, eCrear);
        var folio = t.GetProperty("folio").GetString()!;

        // RF-DOC-04 (DIO-9) y #986: la constancia de una persona física no pide ni el recibo predial ni la INE.
        Assert.Equal(0, t.GetProperty("requisitos").GetArrayLength());
        Assert.Equal(HttpStatusCode.Accepted, (await Post(ca, $"/api/v1/tramites/{folio}/aceptacion/codigo")).Item1);
        var textoCorreo = await Escenario.Escalar<string>(
            "SELECT c.payload->>'texto' FROM auditoria.cola_trabajo c JOIN seguridad.usuario x ON x.correo::text = c.payload->>'para' WHERE x.usuario_id = @u ORDER BY trabajo_id DESC LIMIT 1",
            new { u = uCiu.Valor });
        var codigo = Regex.Match(textoCorreo, @"(?m)^\d{6}$").Value;
        var (eAceptar, aceptado) = await Post(ca, $"/api/v1/tramites/{folio}/aceptacion", new { codigo });
        Assert.Equal((HttpStatusCode.OK, "recibido"), (eAceptar, aceptado.GetProperty("estado").GetString()));

        // Aparece un adeudo de hace 4 años: no deja pasar a por_pagar al enviarla, y no se mueve de «recibido».
        await Escenario.Sql(
            "INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado) VALUES (@p, @e, @b, 300, 0)",
            new { p = predioId, e = hace4Anos.Ejercicio, b = hace4Anos.Periodo });
        var (eAdeudo, pAdeudo) = await Post(ca, $"/api/v1/tramites/{folio}/enviar-revision");
        Assert.Equal(HttpStatusCode.Conflict, eAdeudo);
        Assert.Contains("adeudo de predial", Texto(pAdeudo, "detail"), StringComparison.Ordinal);
        Assert.Equal("recibido", Texto((await Get(ca, $"/api/v1/tramites/{folio}")).Item2, "estado"));

        // Se pone al corriente en los últimos 30 bimestres (lo prescrito sigue sin pagar): pasa a por_pagar.
        await Escenario.Sql(
            "UPDATE padron.historial_predial SET pagado = 300, fecha_pago = catalogo.hoy() WHERE predio_id = @p AND ejercicio = @e AND periodo = @b",
            new { p = predioId, e = hace4Anos.Ejercicio, b = hace4Anos.Periodo });
        await Escenario.EnviarARevision(ca, folio, queda: "por_pagar");

        // Si vuelve a haber adeudo antes de abrir la orden de pago: no abre orden ni cobra.
        await Escenario.Sql(
            "UPDATE padron.historial_predial SET pagado = 0, fecha_pago = NULL WHERE predio_id = @p AND ejercicio = @e AND periodo = @b",
            new { p = predioId, e = hace4Anos.Ejercicio, b = hace4Anos.Periodo });
        using (var reqPago = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos"))
        {
            Content = JsonContent.Create(new { metodo = "bank_account" }),
        })
        {
            reqPago.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            var (ePagoBloq, _) = await Leer(await ca.SendAsync(reqPago));
            Assert.Equal(HttpStatusCode.Conflict, ePagoBloq);
        }
        Assert.Equal(0L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio",
            new { folio }));

        // Al corriente sí abre orden de pago y completa el pago.
        await Escenario.Sql(
            "UPDATE padron.historial_predial SET pagado = 300, fecha_pago = catalogo.hoy() WHERE predio_id = @p AND ejercicio = @e AND periodo = @b",
            new { p = predioId, e = hace4Anos.Ejercicio, b = hace4Anos.Periodo });
        string openpayId;
        using (var reqPagoOk = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/tramites/{folio}/pagos"))
        {
            Content = JsonContent.Create(new { metodo = "bank_account" }),
        })
        {
            reqPagoOk.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
            var (ePagoOk, cargo) = await Leer(await ca.SendAsync(reqPagoOk));
            Assert.Equal(HttpStatusCode.Created, ePagoOk);
            openpayId = cargo.GetProperty("openpay_id").GetString()!;
        }
        var falsa = (PasarelaFalsa)api.Services.GetRequiredService<IPasarelaPago>();
        Assert.True(falsa.FijarEstado(openpayId, EstadoCargo.Completed));
        Assert.Equal(HttpStatusCode.OK, (await Post(ca, $"/api/v1/tramites/{folio}/pagos/{openpayId}/verificar")).Item1);

        // #1068: al corriente y pagada se emite sola; el Director ya no tiene nada que firmar. El adeudo se vuelve a
        // comprobar al confirmarse el pago (EmisionPruebas.Issue_1068_ConAdeudoAlConfirmarseElPagoLaConstanciaEsperaAlDirector).
        Assert.Equal("emitido", await Escenario.Escalar<string>(
            "SELECT estado::text FROM tramites.tramite WHERE folio = @folio", new { folio }));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(dir, $"/api/v1/tramites/{folio}/firmar")).Item1);
    }
}
