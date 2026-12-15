namespace Catastro.Api.Tests;

/// <summary>SIN_SEGUNDO_FACTOR quita el TOTP solo en local: con una URL pública de verdad, la API no arranca.</summary>
public class ConfiguracionPruebas
{
    private static Configuracion Con(string? urlPublica, string? sinSegundoFactor)
    {
        var entorno = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["DATABASE_URL"] = "postgres://app@localhost/catastro",
            ["DATABASE_URL_PUBLICO"] = "postgres://publico@localhost/catastro",
            ["URL_PUBLICA"] = urlPublica,
            ["SIN_SEGUNDO_FACTOR"] = sinSegundoFactor,
        };
        return Configuracion.DesdeEntorno(n => entorno.GetValueOrDefault(n));
    }

    [Fact]
    public void PorOmisionSePideElSegundoFactor() => Assert.False(Con("http://localhost:5173", null).SinSegundoFactor);

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173")]
    [InlineData(null)]
    public void EnLocalSePuedeQuitar(string? url) => Assert.True(Con(url, "1").SinSegundoFactor);

    [Theory]
    [InlineData("https://pakofx.online")]
    [InlineData("https://localhost.pakofx.online")]
    public void FueraDeLocalLaApiNoArranca(string url) =>
        Assert.Throws<InvalidOperationException>(() => Con(url, "1"));
}
