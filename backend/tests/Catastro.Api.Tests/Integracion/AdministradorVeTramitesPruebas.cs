using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #607 (RF-TRA-07, RF-ADM-01, ADR-0011): el Administrador ve, solo para leer, los trámites que piden los
/// ciudadanos, también los cancelados, con quién y cuándo los cancelaron.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class AdministradorVeTramitesPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static Uri U(string r) => new(r, UriKind.Relative);

    private static async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Leer(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, t.Length > 0 && t[0] is '{' or '[' ? JsonElement.Parse(t) : default);
    }

    private static async Task<JsonElement> Get(HttpClient h, string ruta)
    {
        var (e, c) = await Leer(await h.GetAsync(U(ruta)));
        Assert.Equal(HttpStatusCode.OK, e);
        return c;
    }

    private static async Task<string> Pedir(HttpClient ciudadano, UsuarioId dueno)
    {
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(dueno));
        var (e, t) = await Leer(await ciudadano.PostAsync(U("/api/v1/tramites"), JsonContent.Create(new { tipo = "cedula", predio })));
        Assert.Equal(HttpStatusCode.Created, e);
        return t.GetProperty("folio").GetString()!;
    }

    private static string[] Folios(JsonElement pagina) =>
        [.. pagina.GetProperty("elementos").EnumerateArray().Select(t => t.GetProperty("folio").GetString()!)];

    [Fact]
    public async Task ElAdministradorVeLosPedidosYLosCancelados()
    {
        var (cCiu, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (cAdm, _) = await Escenario.ClienteCon(api, Rol.Administrador);
        var pedido = await Pedir(cCiu, ciu);
        var cancelado = await Pedir(cCiu, ciu);
        var (e, _) = await Leer(await cCiu.PostAsync(U($"/api/v1/tramites/{cancelado}/cancelar"), null));
        Assert.Equal(HttpStatusCode.OK, e);

        // Sin filtro: solo los abiertos.
        var abiertos = Folios(await Get(cAdm, "/api/v1/tramites?por_pagina=100"));
        Assert.Contains(pedido, abiertos);
        Assert.DoesNotContain(cancelado, abiertos);

        // Con el filtro «Cancelado» (como lo manda la bandeja, sin abiertos=false) sí aparece.
        var cancelados = Folios(await Get(cAdm, "/api/v1/tramites?estado=cancelado&por_pagina=100"));
        Assert.Contains(cancelado, cancelados);
        Assert.DoesNotContain(pedido, cancelados);
        Assert.Contains(pedido, Folios(await Get(cAdm, "/api/v1/tramites?estado=recibido&por_pagina=100")));

        // En el detalle, el historial dice quién lo canceló y cuándo.
        var detalle = await Get(cAdm, $"/api/v1/tramites/{cancelado}");
        Assert.Equal("cancelado", detalle.GetProperty("estado").GetString());
        var ultimo = detalle.GetProperty("eventos").EnumerateArray().Last();
        Assert.Equal("cancelado", ultimo.GetProperty("a").GetString());
        Assert.False(string.IsNullOrWhiteSpace(ultimo.GetProperty("quien").GetString()));
        Assert.Equal(JsonValueKind.String, ultimo.GetProperty("creado_en").ValueKind);

        // Solo lectura: el Administrador no cancela.
        Assert.Equal(HttpStatusCode.Forbidden, (await cAdm.PostAsync(U($"/api/v1/tramites/{pedido}/cancelar"), null)).StatusCode);
    }
}
