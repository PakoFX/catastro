using System.Net;
using System.Text;
using System.Text.Json;
using Catastro.Core;

namespace Catastro.Api.Tests.Integracion;

/// <summary>#691: un NUL (<c>\u0000</c>) en el texto es 422 «Hay caracteres no válidos», no un 500 al llegar a la base.</summary>
[Trait("Category", "Integracion")]
public sealed class CaracterNulPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static async Task<(HttpStatusCode Estado, JsonElement Json)> Post(HttpClient http, string ruta, string cuerpo)
    {
        using var contenido = new StringContent(cuerpo, Encoding.UTF8, "application/json");
        var r = await http.PostAsync(new Uri(ruta, UriKind.Relative), contenido);
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 ? JsonDocument.Parse(texto).RootElement.Clone() : default);
    }

    private static void EsInvalido((HttpStatusCode Estado, JsonElement Json) r, string campo)
    {
        Assert.True(r.Estado == HttpStatusCode.UnprocessableEntity, $"{r.Estado}: {r.Json}");
        Assert.Equal("Hay caracteres no válidos", r.Json.GetProperty("campos").GetProperty(campo).GetString());
    }

    [Theory]
    [InlineData("/api/v1/sesiones", """{"correo":"a@b.mx","contrasena":"una\u0000clave"}""", "contrasena")]
    [InlineData("/api/v1/cuentas/recuperar", """{"correo":"a\u0000@b.mx"}""", "correo")]
    [InlineData("/api/v1/cuentas", """{"tipo_persona":"fisica","nombre":"Ana\u0000","primer_apellido":"Ruiz"}""", "nombre")]
    public async Task SinSesionResponde422(string ruta, string cuerpo, string campo)
    {
        using var http = api.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        EsInvalido(await Post(http, ruta, cuerpo), campo);
    }

    [Theory]
    [InlineData("/api/v1/predios/vincular", """{"folio_recibo":"REC\u0000-1"}""", "folio_recibo")]
    [InlineData("/api/v1/tramites/alta", """{"tipo_predio":"urbano","domicilio":"Calle 1\u0000"}""", "domicilio")]
    public async Task ConSesionResponde422(string ruta, string cuerpo, string campo)
    {
        var (http, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        using (http)
        {
            EsInvalido(await Post(http, ruta, cuerpo), campo);
        }
    }

    [Fact]
    public async Task EnLaConsultaResponde422()
    {
        var (http, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        using (http)
        {
            var r = await http.GetAsync(new Uri("/api/v1/tramites?q=a%00b", UriKind.Relative));
            var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
            Assert.True(r.StatusCode == HttpStatusCode.UnprocessableEntity, $"{r.StatusCode}: {json}");
            Assert.Equal("Hay caracteres no válidos", json.GetProperty("campos").GetProperty("q").GetString());
        }
    }
}
