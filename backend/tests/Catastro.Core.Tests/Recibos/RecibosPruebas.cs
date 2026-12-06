using Catastro.Core.Recibos;

namespace Catastro.Core.Tests.Recibos;

public class RecibosPruebas
{
    [Fact]
    public void Rf_40_PendienteVencidoSeMuestraVencido()
    {
        var hoy = new DateOnly(2026, 11, 13);
        var inicio = new DateOnly(2026, 9, 1);
        Assert.Equal(EstadoRecibo.Vencido, EstadoRecibo.Pendiente.Efectivo(inicio, hoy.AddDays(-1), hoy));
        Assert.Equal(EstadoRecibo.Pendiente, EstadoRecibo.Pendiente.Efectivo(inicio, hoy, hoy));
        Assert.Equal(EstadoRecibo.Pagado, EstadoRecibo.Pagado.Efectivo(inicio, hoy.AddDays(-99), hoy));
    }

    /// <summary>Los mismos casos que prueba <c>padron.predial_prescrito</c> en la integración.</summary>
    public static TheoryData<int, int, string, bool> CasosPrescripcion => new()
    {
        { 2022, 1, "2026-12-06", false }, // el bimestre 30 contando nov-dic 2026
        { 2021, 6, "2026-12-06", true },  // el 31
        { 2026, 6, "2026-12-06", false },
        { 2021, 6, "2026-10-31", false }, // un bimestre antes, todavía se cobra
        { 2021, 1, "2026-01-01", true },
        { 2021, 2, "2026-01-01", false },
    };

    [Theory]
    [MemberData(nameof(CasosPrescripcion))]
    public void Rf_Pag_09_PrescribeFueraDeLosUltimos30Bimestres(int ejercicio, int periodo, string hoy, bool prescrito) =>
        Assert.Equal(prescrito, ReglasRecibos.Prescrito(ejercicio, periodo, DateOnly.Parse(hoy, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Rf_40_PendientePrescritoSeMuestraPrescrito()
    {
        var hoy = new DateOnly(2026, 12, 6);
        Assert.Equal(EstadoRecibo.Prescrito, EstadoRecibo.Pendiente.Efectivo(new DateOnly(2021, 11, 1), new DateOnly(2021, 12, 31), hoy));
        Assert.Equal(EstadoRecibo.Vencido, EstadoRecibo.Pendiente.Efectivo(new DateOnly(2022, 1, 1), new DateOnly(2022, 2, 28), hoy));
        Assert.Equal(EstadoRecibo.Pagado, EstadoRecibo.Pagado.Efectivo(new DateOnly(2010, 1, 1), new DateOnly(2010, 2, 28), hoy));
    }
}
