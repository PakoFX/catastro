namespace Catastro.Api.Tests;

/// <summary>SIN_SEGUNDO_FACTOR=1 apaga el TOTP del personal, y solo en local.</summary>
public sealed class SinSegundoFactorPruebas
{
    private static Configuracion Leer(string? sinTotp, string? urlPublica) =>
        Configuracion.DesdeEntorno(n => n switch
        {
            "DATABASE_URL" => "postgres://app@localhost/catastro",
            "DATABASE_URL_PUBLICO" => "postgres://publico@localhost/catastro",
            "SIN_SEGUNDO_FACTOR" => sinTotp,
            "URL_PUBLICA" => urlPublica,
            _ => null,
        });

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public void SoloConUnoSeApaga(string? valor, bool apagado) =>
        Assert.Equal(apagado, Leer(valor, null).SinSegundoFactor);

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173")]
    public void EnLocalSePermite(string url) => Assert.True(Leer("1", url).SinSegundoFactor);

    [Theory]
    [InlineData("https://pakofx.online")]
    [InlineData("https://staging.pakofx.online")]
    public void FueraDeLocalLaApiNoArranca(string url) =>
        Assert.Throws<InvalidOperationException>(() => Leer("1", url));
}
