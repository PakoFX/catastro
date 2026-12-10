using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

// MIG-8 (#307): el motivo de reasignar, soltar, rechazar o devolver un caso no acepta cualquier texto.
public class MotivoCasoPruebas
{
    [Theory]
    [InlineData("Se va de vacaciones")]
    [InlineData("  No procede  ")]
    [InlineData("Falta el croquis\nfirmado")]
    public void AceptaUnMotivoConSentido(string texto) => Assert.Equal(texto.Trim(), MotivoCaso.Exigir(texto));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aafwqf")]
    [InlineData("aafwqfaafwqfaafwqf")] // una sola palabra, aunque sea larga
    [InlineData("No sé")] // dos palabras, pero muy corto
    [InlineData("12345 67890 12")] // sin letras no son palabras
    public void RechazaUnMotivoSinSentido(string? texto)
    {
        var e = Assert.Throws<Validacion>(() => MotivoCaso.Exigir(texto));
        Assert.Equal("motivo", e.Campo);
    }

    [Fact]
    public void ElCampoSeLlamaComoSePide() =>
        Assert.Equal("razon", Assert.Throws<Validacion>(() => MotivoCaso.Exigir("x", "razon")).Campo);

    [Fact]
    public void TieneUnMaximo() =>
        Assert.Throws<Validacion>(() => MotivoCaso.Exigir("palabra " + new string('a', MotivoCaso.Maximo)));
}
