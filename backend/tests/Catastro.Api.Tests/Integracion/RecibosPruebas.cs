using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>RF-40: recibos del predial. RF-RET-01: luz y agua se retiraron.</summary>
[Trait("Category", "Integracion")]
public sealed class RecibosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(HttpClient http, string ruta)
    {
        var r = await http.GetAsync(U(ruta));
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    [Fact]
    public async Task Rf_40_HistorialDelPredial()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cb, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        var ruta = $"/api/v1/predios/{uuid}/recibos";

        var (e, vacio) = await Get(ca, ruta);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(0, vacio.GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await Get(cb, ruta)).Estado);

        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado, fecha_pago)
            VALUES (@id, 2025, 5, 100, 100, '2025-09-20'), (@id, 2025, 6, 120.50, 0, NULL)
            """,
            new { id });
        var (_, h) = await Get(ca, $"{ruta}?por_pagina=1");
        Assert.Equal(2, h.GetProperty("total").GetInt64());
        var ultimo = Assert.Single(h.GetProperty("elementos").EnumerateArray());
        Assert.Equal("120.50", ultimo.GetProperty("importe").GetString());
        Assert.Equal("vencido", ultimo.GetProperty("estado").GetString());
        Assert.Equal("2025-12-31", ultimo.GetProperty("periodo_fin").GetString()); // el último día, no el exclusivo
        var (_, h2) = await Get(ca, $"{ruta}?pagina=2&por_pagina=1");
        Assert.Equal("pagado", h2.GetProperty("elementos")[0].GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get(ca, $"{ruta}?pagina=x")).Estado);
    }

    /// <summary>RF-40: si el dueño llegó por un trámite, el historial empieza en el bimestre en que adquirió (como el adeudo).</summary>
    [Fact]
    public async Task Rf_40_HistorialDesdeLaAdquisicion()
    {
        var (ca, a) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (id, uuid) = await Escenario.Predio(await Escenario.PersonaDe(a));
        await Escenario.AsignarClave(id);
        await Escenario.Sql(
            """
            INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base, pagado)
            SELECT @id, 2025, p, 100, 0 FROM generate_series(1, 6) p
            """,
            new { id });
        var ruta = $"/api/v1/predios/{uuid}/recibos?por_pagina=100";
        Assert.Equal(6, (await Get(ca, ruta)).Cuerpo.GetProperty("total").GetInt64()); // de la carga del padrón: todo

        var r = await ca.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "no_adeudo", predio = uuid }));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var folio = JsonElement.Parse(await r.Content.ReadAsStringAsync()).GetProperty("folio").GetString();
        await Escenario.Sql(
            """
            UPDATE padron.propietario_predio
               SET tramite_id = (SELECT tramite_id FROM tramites.tramite WHERE folio = @folio), vigencia = daterange('2025-07-15', NULL)
             WHERE predio_id = @id
            """,
            new { id, folio });
        var (_, h) = await Get(ca, ruta);
        Assert.Equal(3, h.GetProperty("total").GetInt64()); // jul-ago (adquirió a medio bimestre), sep-oct y nov-dic
        Assert.Equal(
            ["2025-11-01", "2025-09-01", "2025-07-01"],
            h.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("periodo_inicio").GetString()));
    }

    [Fact]
    public async Task Rf_Ret_01_LuzYAguaRetirados()
    {
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        foreach (var ruta in new[] { $"/api/v1/predios/{uuid}/contratos", $"/api/v1/predios/{uuid}/recibos", "/api/v1/recibos/convenio" })
        {
            var r = await ges.PostAsync(U(ruta), null);
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{ruta}: {r.StatusCode}");
        }
        // Lo guardado se conserva, pero la app ya no escribe ahí.
        await Escenario.Sql(
            """
            DO $$ BEGIN
                ASSERT NOT EXISTS (SELECT 1 FROM seguridad.permiso WHERE permiso IN ('recibo:subir:propios', 'recibo:capturar:todos'));
                ASSERT NOT has_table_privilege('catastro_app', 'padron.contrato_servicio', 'INSERT');
                ASSERT NOT has_table_privilege('catastro_app', 'padron.recibo_servicio', 'INSERT');
            END $$
            """);
    }

    /// <summary>Ver recibos es de quien ve el predio: CIU y MOR los suyos; GES y DIR todos. ADM no entra.</summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 404)]
    [InlineData(Rol.Moral, 404)]
    [InlineData(Rol.Gestor, 200)]
    [InlineData(Rol.Director, 200)]
    [InlineData(Rol.Administrador, 403)]
    public async Task Rf_40_PermisosPorRol(Rol rol, int ver)
    {
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        var (http, _) = await Escenario.ClienteCon(api, rol);
        Assert.Equal((HttpStatusCode)ver, (await Get(http, $"/api/v1/predios/{uuid}/recibos")).Estado);
    }
}
