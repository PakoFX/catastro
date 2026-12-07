using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Tarea 6 de docs/pendientes.md (puntos 2 y 4 del profe): la línea del tiempo dice quién hizo cada paso y el
/// detalle trae al Gestor y al Director. El personal ve nombres; el ciudadano, solo el rol; nadie ve lo ajeno.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class ActoresTramitePruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient h, string ruta)
    {
        var r = await h.GetAsync(U(ruta));
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] == '{' ? JsonElement.Parse(t) : default);
    }

    private static string[] Quienes(JsonElement detalle) =>
        [.. detalle.GetProperty("eventos").EnumerateArray().Select(e => e.GetProperty("quien").GetString() ?? "(null)")];

    private static string? Texto(JsonElement e, string campo) =>
        e.GetProperty(campo).ValueKind == JsonValueKind.Null ? null : e.GetProperty(campo).GetString();

    [Fact]
    public async Task ElPersonalVeNombresYElCiudadanoSoloRoles()
    {
        var dueno = Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);
        await using var conexion = new NpgsqlConnection(dueno);

        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cOtro, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cGes, ges) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (cDir, dir) = await Escenario.ClienteCon(api, Rol.Director);
        const string sqlNombre = "UPDATE padron.persona p SET nombres = @n, apellido_paterno = @a FROM seguridad.usuario u WHERE u.persona_id = p.persona_id AND u.usuario_id = @u";
        await conexion.ExecuteAsync(sqlNombre, new { n = "Gema", a = "Gestora", u = ges.Valor });
        await conexion.ExecuteAsync(sqlNombre, new { n = "Dario", a = "Director", u = dir.Valor });

        // El Director necesita una llave vigente para firmar.
        var correoDir = await conexion.ExecuteScalarAsync<string>("SELECT correo::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = dir.Valor });
        var kid = $"prueba-{Guid.CreateVersion7():N}";
        var llave = Path.Combine(Path.GetTempPath(), $"{kid}.key");
        await LlaveLocal.Registrar(dueno, llave, kid, correoDir!, TextWriter.Null);
        File.Delete(llave);

        var (predioId, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));
        await Escenario.AsignarClave(predioId);
        var solicitud = await cCiu.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio }));
        Assert.Equal(HttpStatusCode.Created, solicitud.StatusCode);
        var folio = JsonElement.Parse(await solicitud.Content.ReadAsStringAsync()).GetProperty("folio").GetString()!;

        // El Gestor llevó el caso hasta la firma (revisión y pago van por sus propias pruebas); el sistema lo pasó a revisión.
        await conexion.ExecuteAsync(
            """
            UPDATE tramites.tramite SET estado = 'por_autorizar', asignado_a = @ges, atendido_por = @ges WHERE folio = @folio;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, usuario_id)
            SELECT tramite_id, 'recibido', 'en_revision', NULL FROM tramites.tramite WHERE folio = @folio;
            INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, usuario_id)
            SELECT tramite_id, 'en_revision', 'por_autorizar', @ges FROM tramites.tramite WHERE folio = @folio;
            """,
            new { folio, ges = ges.Valor });
        await Escenario.Capturar(folio, ges);
        var firma = await cDir.PostAsync(U($"/api/v1/tramites/{folio}/firmar"), null);
        Assert.Equal(HttpStatusCode.OK, firma.StatusCode);

        var ruta = $"/api/v1/tramites/{folio}";
        var nombreCiu = await conexion.ExecuteScalarAsync<string>(
            "SELECT concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno) FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u",
            new { u = ciu.Valor });

        // Director y Gestor: nombres en cada paso y en el detalle.
        foreach (var personal in new[] { cDir, cGes })
        {
            var (e, d) = await Get(personal, ruta);
            Assert.Equal(HttpStatusCode.OK, e);
            Assert.Equal(new[] { nombreCiu!, "Sistema", "Gema Gestora", "Dario Director" }, Quienes(d));
            Assert.Equal(("Gema Gestora", "Dario Director"), (Texto(d, "gestor"), Texto(d, "director")));
        }

        // Ciudadano: el rol de cada quien, sin nombres del personal ni responsables.
        var (ec, dc) = await Get(cCiu, ruta);
        Assert.Equal(HttpStatusCode.OK, ec);
        Assert.Equal(new[] { "Solicitante", "Sistema", "Gestor de casos", "Director" }, Quienes(dc));
        Assert.Equal(((string?)null, (string?)null), (Texto(dc, "gestor"), Texto(dc, "director")));
        Assert.DoesNotContain("Gema", dc.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Dario", dc.GetRawText(), StringComparison.Ordinal);

        // Otro ciudadano no ve el trámite: el RLS se aplica antes que las funciones de 0051.
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cOtro, ruta)).Estado);
    }
}
