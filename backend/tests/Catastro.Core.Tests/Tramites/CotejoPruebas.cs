using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class CotejoPruebas
{
    [Fact]
    public void Rf_Doc_06_SoloLaEscrituraDeCedulaYConstanciaSeCoteja()
    {
        Assert.True(CotejoTitular.SePide(TipoTramite.Cedula, "ESCRITURA"));
        Assert.True(CotejoTitular.SePide(TipoTramite.NoAdeudo, "ESCRITURA"));
        Assert.False(CotejoTitular.SePide(TipoTramite.Cedula, "INE"));
        Assert.All(
            Enum.GetValues<TipoTramite>().Where(t => t is not (TipoTramite.Cedula or TipoTramite.NoAdeudo)),
            t => Assert.False(CotejoTitular.SePide(t, "ESCRITURA")));
    }

    [Theory]
    [InlineData("Juan Pérez López", "JUAN PEREZ LOPEZ")]
    [InlineData("PÉREZ LÓPEZ, JUAN", "Juan Pérez López")]
    [InlineData("  maría   josé  NÚÑEZ ", "MARIA JOSE NUÑEZ")]
    [InlineData("Constructora del Golfo, S.A. de C.V.", "CONSTRUCTORA DEL GOLFO SA DE CV")]
    public void Rf_Doc_06_ElMismoNombreCoincideAunqueCambienAcentosOrdenYSignos(string enDocumento, string titular)
    {
        Assert.True(CotejoTitular.Coincide(enDocumento, titular));
        Assert.Null(CotejoTitular.Motivo(enDocumento, titular));
    }

    [Theory]
    [InlineData("Juan Pérez", "Juan Pérez López")]
    [InlineData("Juana Pérez López", "Juan Pérez López")]
    [InlineData("Juan Pérez López Ruiz", "Juan Pérez López")]
    public void Rf_Doc_06_OtroNombreNoCoincideYDiceElMotivo(string enDocumento, string titular)
    {
        Assert.False(CotejoTitular.Coincide(enDocumento, titular));
        var motivo = CotejoTitular.Motivo(enDocumento, titular);
        Assert.NotNull(motivo);
        Assert.Contains(enDocumento, motivo, StringComparison.Ordinal);
        Assert.Contains(titular, motivo, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(", .")]
    public void Rf_Doc_06_SinNombreNoSeAprueba(string? enDocumento)
    {
        Assert.False(CotejoTitular.Coincide(enDocumento ?? "", "Juan Pérez López"));
        Assert.NotNull(CotejoTitular.Motivo(enDocumento, "Juan Pérez López"));
    }

    /// <summary>#876: el nombre escrito al cotejar tiene tope.</summary>
    [Fact]
    public void ElTitularEscritoTieneTope() =>
        Assert.Equal($"Máximo {CotejoTitular.TitularMaximo} caracteres", CotejoTitular.Motivo(new string('a', 300_000), "Juan Pérez López"));
}
