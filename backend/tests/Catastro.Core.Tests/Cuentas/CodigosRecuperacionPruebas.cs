using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;

namespace Catastro.Core.Tests.Cuentas;

/// <summary>RF-CTA-15 (#889): forma de los códigos de recuperación.</summary>
public class CodigosRecuperacionPruebas
{
    private sealed class Azar : IAleatorio
    {
        public string Token() => throw new NotSupportedException();

        public string Codigo6() => throw new NotSupportedException();
    }

    [Fact]
    public void Rf_Cta_15_DiezCodigosDistintosConGuion()
    {
        var codigos = CodigosRecuperacion.Generar(new Azar());
        Assert.Equal(CodigosRecuperacion.Cantidad, codigos.Count);
        Assert.Equal(codigos.Count, codigos.Distinct(StringComparer.Ordinal).Count());
        Assert.All(codigos, c => Assert.Matches("^[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$", c));
        Assert.All(codigos, c => Assert.Equal(c.Replace("-", "", StringComparison.Ordinal), CodigosRecuperacion.Normalizar(c)));
    }

    [Theory]
    [InlineData("abcd-efgh", "ABCDEFGH")]
    [InlineData(" ABCD EFGH ", "ABCDEFGH")]
    [InlineData("ABCDEFGH", "ABCDEFGH")]
    [InlineData("123456", null)] // el de la app autenticadora
    [InlineData("ABCD-EFG0", null)] // 0 y O, 1 e I no existen
    [InlineData("ABCD-EFGI", null)]
    [InlineData("ABCD-EFGHJ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Rf_Cta_15_NormalizaLoQueSeTeclea(string? texto, string? esperado) =>
        Assert.Equal(esperado, CodigosRecuperacion.Normalizar(texto));
}
