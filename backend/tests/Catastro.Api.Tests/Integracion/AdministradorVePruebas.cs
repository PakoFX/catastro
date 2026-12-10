using System.Net;
using System.Net.Http.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// MIG-19 (#499, ADR-0011): el Administrador ve lo mismo que el Director en el mapa del personal y en los recibos del
/// predio, sin trazar, vincular ni cobrar.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class AdministradorVePruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<HttpStatusCode> Get(HttpClient h, string ruta) => (await h.GetAsync(U(ruta))).StatusCode;

    [Fact]
    public async Task ElAdministradorVeElMapaYLosRecibosPeroNoTrazaVinculaNiCobra()
    {
        var (id, uuid) = await Escenario.Predio(null);
        await Escenario.AsignarClave(id);
        var (adm, _) = await Escenario.ClienteCon(api, Rol.Administrador);

        // Ve como el Director: búsqueda, ficha y geometría ajenas, teselas y recibos del predial.
        Assert.Equal(HttpStatusCode.OK, await Get(adm, "/api/v1/predios"));
        Assert.Equal(HttpStatusCode.OK, await Get(adm, $"/api/v1/predios/{uuid}"));
        Assert.Equal(HttpStatusCode.OK, await Get(adm, $"/api/v1/predios/{uuid}/geometria"));
        Assert.Equal(HttpStatusCode.OK, await Get(adm, "/api/v1/tiles/predios/15/7000/14000"));
        Assert.Equal(HttpStatusCode.OK, await Get(adm, $"/api/v1/predios/{uuid}/recibos"));
        var permisos = await adm.GetFromJsonAsync<Sesion>(U("/api/v1/sesiones/actual"));
        Assert.Contains("predio:ver:todos", permisos!.Permisos);

        // No tiene predios propios ni vincula, traza, autoriza o cobra.
        Assert.Equal(HttpStatusCode.Forbidden, await Get(adm, "/api/v1/predios/mios"));
        var vincular = await adm.PostAsync(U("/api/v1/predios/vincular"), JsonContent.Create(new { curp = Escenario.CurpUnica().Valor, folio_recibo = "TES-0000-0000000" }));
        Assert.Equal(HttpStatusCode.Forbidden, vincular.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adm.PutAsync(U("/api/v1/ordenes-trabajo/1/trazo"), JsonContent.Create(new { poligonos = Array.Empty<object>() }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adm.PostAsync(U("/api/v1/ordenes-trabajo/1/autorizar"), null)).StatusCode);
        Assert.DoesNotContain(permisos.Permisos, p => p.StartsWith("predio:trazar", StringComparison.Ordinal) || p.StartsWith("cobro:", StringComparison.Ordinal)
            || p.StartsWith("pago:", StringComparison.Ordinal) || p.StartsWith("recibo:", StringComparison.Ordinal));
    }

    private sealed record Sesion(string[] Permisos);
}
