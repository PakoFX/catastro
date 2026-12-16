using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #1116: en Mis trámites el predio salía en «—» cuando el ciudadano ya no lo veía (RLS de cartografia.predio: lo vendió,
/// se dio de baja, se fusionó). Ahora el trámite guarda la clave y la dirección (el último dato conocido) y la API dice
/// por qué ya no lo ve: <c>desvinculado</c>, <c>transferido</c> o <c>baja</c>.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class PredioEnTramitesPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {t}");
        return JsonElement.Parse(t);
    }

    /// <summary>(clave, dirección, situación) del trámite en Mis trámites y en su detalle (deben coincidir).</summary>
    private static async Task<(string? Clave, string? Direccion, string? Situacion)> Predio(HttpClient http, string folio)
    {
        var mios = await Json(await http.GetAsync(U("/api/v1/tramites/mios?tam=100")));
        var fila = mios.GetProperty("elementos").EnumerateArray().Single(e => e.GetProperty("folio").GetString() == folio);
        var detalle = await Json(await http.GetAsync(U($"/api/v1/tramites/{folio}")));
        static (string?, string?, string?) De(JsonElement e) => (
            e.GetProperty("clave").GetString(),
            e.GetProperty("direccion").GetString(),
            e.TryGetProperty("predio_situacion", out var s) ? s.GetString() : null);
        var enLista = De(fila);
        Assert.Equal(enLista, De(detalle));
        return enLista;
    }

    [Fact]
    public async Task Issue_1116_ElTramiteDiceSobreQuePredioFueAunqueYaNoSeaSuyo()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var otra = await Escenario.PersonaDe(await Escenario.Usuario(Rol.Ciudadano));
        var (predio, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predio);
        await Escenario.Sql("UPDATE cartografia.predio SET domicilio_declarado = 'Calle Prueba 7' WHERE predio_id = @predio", new { predio });
        var clave = await Escenario.Escalar<string>("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = @predio", new { predio });

        var creado = await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio = uuid }));
        var folio = (await Json(creado)).GetProperty("folio").GetString()!;
        // Al crearlo, el trámite guarda la foto del predio.
        Assert.Equal((clave, "Calle Prueba 7"), (
            await Escenario.Escalar<string>("SELECT tp.clave FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio }),
            await Escenario.Escalar<string>("SELECT tp.direccion FROM tramites.tramite_predio tp JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio", new { folio })));

        // Suyo: se ve como siempre, sin etiqueta.
        Assert.Equal((clave, "Calle Prueba 7", null), await Predio(ca, folio));

        // Otro es el dueño y él nunca lo fue: «desvinculado», con la clave y la dirección guardadas.
        await Escenario.Sql("UPDATE padron.propietario_predio SET persona_id = @otra WHERE predio_id = @predio", new { otra = otra.Valor, predio });
        Assert.Equal((clave, "Calle Prueba 7", "desvinculado"), await Predio(ca, folio));

        // Fue suyo y ya no: «transferido».
        await Escenario.Sql(
            """
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, vigencia)
            VALUES (@persona, @predio, 'propietario', 100, daterange(catalogo.hoy() - 30, catalogo.hoy() - 10))
            """,
            new { persona = (await Escenario.PersonaDe(a)).Valor, predio });
        Assert.Equal((clave, "Calle Prueba 7", "transferido"), await Predio(ca, folio));

        // Aunque ya no lo vea, si el predio cambia de dirección el trámite guarda la nueva (el último dato conocido).
        await Escenario.Sql("UPDATE cartografia.predio SET domicilio_declarado = 'Avenida Nueva 9' WHERE predio_id = @predio", new { predio });
        Assert.Equal((clave, "Avenida Nueva 9", "transferido"), await Predio(ca, folio));

        // Dado de baja (también al fusionarse o subdividirse): «baja».
        await Escenario.Sql("UPDATE cartografia.predio SET estado = 'baja' WHERE predio_id = @predio", new { predio });
        Assert.Equal((clave, "Avenida Nueva 9", "baja"), await Predio(ca, folio));

        // El personal ve la ficha del predio: sin etiqueta.
        var paraGestor = await Json(await ges.GetAsync(U($"/api/v1/tramites/{folio}")));
        Assert.Equal(clave, paraGestor.GetProperty("clave").GetString());
        Assert.Equal(JsonValueKind.Null, paraGestor.GetProperty("predio_situacion").ValueKind);
    }

    [Fact]
    public async Task Issue_1116_LaSituacionDelPredioSoloSeLaDiceAQuienPidioElTramite()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, b) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (predio, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(predio);
        var folio = (await Json(await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio = uuid }))))
            .GetProperty("folio").GetString()!;
        var tramite = await Escenario.Escalar<long>("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio });

        // La función es SECURITY DEFINER: a quien no pidió el trámite no le dice nada, ni siquiera si el predio existe.
        async Task<string?> Situacion(UsuarioId quien)
        {
            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync("SELECT set_config('app.usuario_id', @u, true), set_config('app.rol', 'CIU', true)",
                new { u = quien.Valor.ToString() }, tx);
            return await c.ExecuteScalarAsync<string?>("SELECT tramites.situacion_predio(@tramite, @predio)", new { tramite, predio }, tx);
        }
        Assert.Equal("desvinculado", await Situacion(a)); // sigue siendo suyo, pero la función no la llama la API si lo ve
        Assert.Null(await Situacion(b));
    }
}
