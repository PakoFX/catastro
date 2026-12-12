using Catastro.Api.Infra;

namespace Catastro.Api.Tests;

/// <summary>#872: las escrituras con un <c>Origin</c> ajeno se rechazan; las lecturas y las que no lo traen, no.</summary>
public sealed class OrigenEscriturasPruebas
{
    private static readonly string[] Permitidos = ["https://pakofx.online", "http://localhost:5173"];

    [Theory]
    [InlineData("POST", null, "pakofx.online")]
    [InlineData("POST", "", "pakofx.online")]
    [InlineData("POST", "https://pakofx.online", "pakofx.online")]
    [InlineData("DELETE", "http://localhost:5173", "localhost:8080")]
    [InlineData("PATCH", "http://192.168.1.20:5173", "192.168.1.20:5173")]
    [InlineData("GET", "http://evil.example", "pakofx.online")]
    [InlineData("OPTIONS", "http://evil.example", "pakofx.online")]
    public void Acepta(string metodo, string? origen, string host) =>
        Assert.True(OrigenEscrituras.Permitido(metodo, origen, host, Permitidos));

    [Theory]
    [InlineData("POST", "http://evil.example", "pakofx.online")]
    [InlineData("PUT", "https://pakofx.online.evil.example", "pakofx.online")]
    [InlineData("DELETE", "http://pakofx.online", "pakofx.online:8443")]
    [InlineData("POST", "null", "pakofx.online")]
    [InlineData("POST", "file:///tmp/x.html", "pakofx.online")]
    public void Rechaza(string metodo, string origen, string host) =>
        Assert.False(OrigenEscrituras.Permitido(metodo, origen, host, Permitidos));
}
