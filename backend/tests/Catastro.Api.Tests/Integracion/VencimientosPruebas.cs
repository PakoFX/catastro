using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// DIO-5 (RF-DOC-02, RF-TRA-04, ERS §8): con el reloj adelantado, un adjunto vencido pide reemplazo (el trámite pasa a
/// observaciones) y un trámite que no corrige a tiempo vence, con su aviso por correo en la cola.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class VencimientosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static readonly byte[] Pdf = "%PDF-1.4\n% prueba\n"u8.ToArray();

    private sealed class RelojFijo(DateTimeOffset ahora) : IReloj
    {
        public DateTimeOffset Ahora() => ahora;
    }

    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode, JsonElement)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static async Task<JsonElement> Subir(HttpClient http, string folio, string clave)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(clave), "tipo");
        var archivo = new ByteArrayContent(Pdf);
        archivo.Headers.ContentType = new("application/pdf");
        form.Add(archivo, "archivo", "doc.pdf");
        var (e, t) = await Leer(await http.PostAsync(U($"/api/v1/tramites/{folio}/documentos"), form));
        Assert.True(e == HttpStatusCode.OK, t.ToString());
        return t;
    }

    private static long IdDe(JsonElement t, string clave) =>
        t.GetProperty("requisitos").EnumerateArray().First(r => r.GetProperty("clave").GetString() == clave)
            .GetProperty("documento").GetProperty("id").GetInt64();

    private static string EstadoDe(JsonElement t, string clave) =>
        t.GetProperty("requisitos").EnumerateArray().First(r => r.GetProperty("clave").GetString() == clave)
            .GetProperty("documento").GetProperty("estado").GetString()!;

    [Fact]
    public async Task Dio_5_AdjuntoVencidoPideReemplazoYObservacionesSinRespuestaVencen()
    {
        var pg = api.Services.GetRequiredService<PgSistema>();
        var ahora = DateTimeOffset.UtcNow;
        var hoy = PlazosExpediente.DiaLocal(ahora);
        // Como dueño de la base: la cola y los documentos tienen RLS.
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

        var (ca, usuario) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(usuario));
        var (e, t) = await Leer(await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio })));
        Assert.Equal(HttpStatusCode.Created, e);
        var folio = t.GetProperty("folio").GetString()!;
        var tramite = new TramiteId(await c.ExecuteScalarAsync<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }));
        Task<bool> Encolado(string tipo, string campo, long valor) => c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = @tipo AND (payload->>@campo)::bigint = @valor)",
            new { tipo, campo, valor });

        // 1. Al registrarse, un tipo con vigencia guarda su último día y programa su revisión. Se prueba con un
        //    plano opcional y una vigencia temporal en el catálogo.
        await Escenario.AgregarOpcional(folio, "PLANO_TOPOGRAFICO");
        await c.ExecuteAsync("UPDATE catalogo.tipo_documento SET vigencia_dias = 30 WHERE clave = 'PLANO_TOPOGRAFICO'");
        try
        {
            t = await Subir(ca, folio, "PLANO_TOPOGRAFICO");
        }
        finally
        {
            await c.ExecuteAsync("UPDATE catalogo.tipo_documento SET vigencia_dias = NULL WHERE clave = 'PLANO_TOPOGRAFICO'");
        }
        var plano = IdDe(t, "PLANO_TOPOGRAFICO");
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT fecha_vigencia = @v::date FROM tramites.documento WHERE documento_id = @plano",
            new { v = hoy.AddDays(30).ToDateTime(TimeOnly.MinValue), plano }));
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT ejecutar_en = @en FROM auditoria.cola_trabajo WHERE tipo = 'vencer_documento' AND (payload->>'documento_id')::bigint = @plano",
            new { en = PlazosExpediente.InicioDelDia(hoy.AddDays(31)), plano }));

        // 2. La INE vence a los 5 días (vigencia puesta a mano) mientras ventanilla revisa la escritura.
        await Escenario.ConIne(folio);
        t = await Subir(ca, folio, "INE");
        await Subir(ca, folio, "ESCRITURA");
        t = await Escenario.EnviarARevision(ca, folio);
        var ine = IdDe(t, "INE");
        Assert.Equal(HttpStatusCode.OK, (await ges.PostAsync(U($"/api/v1/tramites/{folio}/documentos/{ine}/revision"), JsonContent.Create(new { aprobar = true }))).StatusCode);
        await c.ExecuteAsync("UPDATE tramites.documento SET fecha_vigencia = @v::date WHERE documento_id = @ine", new { v = hoy.AddDays(5).ToDateTime(TimeOnly.MinValue), ine });

        // Al día 3 sigue vigente: no cambia y se vuelve a programar.
        await new ManejadorVencerDocumento(pg, new RelojFijo(ahora.AddDays(3))).Ejecutar(new VencerDocumento(new DocumentoId(ine)), CancellationToken.None);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal(("aprobado_manual", "en_revision"), (EstadoDe(t, "INE"), t.GetProperty("estado").GetString()));
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT max(ejecutar_en) = @en FROM auditoria.cola_trabajo WHERE tipo = 'vencer_documento' AND (payload->>'documento_id')::bigint = @ine",
            new { en = PlazosExpediente.InicioDelDia(hoy.AddDays(6)), ine }));

        // Al día 10 ya venció: pide reemplazo y el trámite pasa a observaciones, con su aviso y su plazo.
        await new ManejadorVencerDocumento(pg, new RelojFijo(ahora.AddDays(10))).Ejecutar(new VencerDocumento(new DocumentoId(ine)), CancellationToken.None);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal(("vencido", "observaciones"), (EstadoDe(t, "INE"), t.GetProperty("estado").GetString()));
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'avisar_tramite' AND (payload->>'tramite_id')::bigint = @id AND lower(payload->>'estado') = 'observaciones')",
            new { id = tramite.Valor }));
        Assert.True(await Encolado("vencer_observaciones", "tramite_id", tramite.Valor));

        // Reemplaza la INE y la envía: vuelve a revisión.
        t = await Subir(ca, folio, "INE");
        Assert.Equal("observaciones", t.GetProperty("estado").GetString());
        t = await Escenario.EnviarARevision(ca, folio);

        // 3. Ventanilla aprueba lo demás, rechaza la escritura y el solicitante ya no responde.
        foreach (var clave in new[] { "INE", "PLANO_TOPOGRAFICO" })
        {
            Assert.Equal(HttpStatusCode.OK, (await ges.PostAsync(U($"/api/v1/tramites/{folio}/documentos/{IdDe(t, clave)}/revision"),
                JsonContent.Create(new { aprobar = true }))).StatusCode);
        }
        var escritura = IdDe(t, "ESCRITURA");
        Assert.Equal(HttpStatusCode.OK, (await ges.PostAsync(U($"/api/v1/tramites/{folio}/documentos/{escritura}/revision"),
            JsonContent.Create(new { aprobar = false, motivo = "La escritura está ilegible" }))).StatusCode);
        await Escenario.EnviarObservaciones(ges, folio);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal("observaciones", t.GetProperty("estado").GetString());
        var observar = new ManejadorVencerObservaciones(pg, new RelojFijo(ahora.AddDays(5)));
        await observar.Ejecutar(new VencerObservaciones(tramite), CancellationToken.None);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal("observaciones", t.GetProperty("estado").GetString()); // 5 naturales: aún en plazo

        // A los 60 días naturales ya pasaron los 15 hábiles: vence, con su correo en la cola.
        await new ManejadorVencerObservaciones(pg, new RelojFijo(ahora.AddDays(60))).Ejecutar(new VencerObservaciones(tramite), CancellationToken.None);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal("vencido", t.GetProperty("estado").GetString());
        Assert.True(await c.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM auditoria.cola_trabajo WHERE tipo = 'avisar_tramite' AND (payload->>'tramite_id')::bigint = @id AND lower(payload->>'estado') = 'vencido')",
            new { id = tramite.Valor }));

        // Un trámite ya vencido no se toca otra vez.
        await new ManejadorVencerObservaciones(pg, new RelojFijo(ahora.AddDays(90))).Ejecutar(new VencerObservaciones(tramite), CancellationToken.None);
        (_, t) = await Leer(await ca.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal("vencido", t.GetProperty("estado").GetString());
    }
}
