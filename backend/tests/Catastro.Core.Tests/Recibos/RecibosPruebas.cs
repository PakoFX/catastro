using Catastro.Core.Recibos;

namespace Catastro.Core.Tests.Recibos;

public class RecibosPruebas
{
    [Fact]
    public void Rf_40_PendienteVencidoSeMuestraVencido()
    {
        var hoy = new DateOnly(2026, 11, 13);
        Assert.Equal(EstadoRecibo.Vencido, EstadoRecibo.Pendiente.Efectivo(hoy.AddDays(-1), hoy));
        Assert.Equal(EstadoRecibo.Pendiente, EstadoRecibo.Pendiente.Efectivo(hoy, hoy));
        Assert.Equal(EstadoRecibo.Pagado, EstadoRecibo.Pagado.Efectivo(hoy.AddDays(-99), hoy));
    }
}
