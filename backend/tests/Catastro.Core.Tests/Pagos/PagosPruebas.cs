using Catastro.Core.Pagos;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Pagos;

// Portadas de crates/core/src/pagos.rs.
public class PagosPruebas
{
    private static OrdenPago Orden() =>
        new(new OrdenPagoId(1), new TramiteId(1), "OP-1", Dinero.Nuevo(350.00m), DateTimeOffset.MinValue, EstadoOrdenPago.Pendiente);

    private static Actor A(Rol rol) => new(new UsuarioId(1), new PersonaId(1), rol);

    private static ReciboOficialGuardado Recibo(DateTimeOffset? canceladoEn = null) =>
        new(1, 2, "REC-2026-0000001", "CAT-2026-000001", Dinero.Nuevo(969.98m), DateTimeOffset.UnixEpoch, canceladoEn, canceladoEn is null ? null : "Cobro duplicado", null, null);

    [Fact]
    public void Rf_Pag_07_CancelarUnReciboExigeJustificacionSiempre()
    {
        // ERS §4.2: sin justificación registrada no se cancela (ni el propio ni ninguno).
        foreach (var m in new string?[] { null, "", "    ", "nada", " ñoño " })
        {
            Assert.Equal("motivo", Assert.Throws<Validacion>(() => CancelacionRecibo.Justificacion(m)).Campo);
        }
        Assert.Equal("Cobro duplicado", CancelacionRecibo.Justificacion("  Cobro duplicado \n"));
        Assert.Equal("ñandú", CancelacionRecibo.Justificacion("ñandú")); // cuenta letras, no bytes
    }

    [Fact]
    public void Rf_Pag_07_UnReciboCanceladoNoSeVuelveACancelar()
    {
        CancelacionRecibo.ExigirVigente(Recibo());
        Assert.False(Recibo().Cancelado);
        Assert.True(Recibo(DateTimeOffset.UnixEpoch).Cancelado);
        Assert.Throws<Conflicto>(() => CancelacionRecibo.ExigirVigente(Recibo(DateTimeOffset.UnixEpoch)));
    }

    [Fact]
    public void OrdenYCancelacion()
    {
        var o = Orden();
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOrden.Cancelar("x"), A(Rol.Gestor)));
        Assert.Throws<Validacion>(() => o.Aplicar(new EventoOrden.Cancelar(" "), A(Rol.Director)));
        o.Aplicar(new EventoOrden.CargoCompletado(), null);
        Assert.Equal(EstadoOrdenPago.Pagada, o.Estado);
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOrden.Expirar(), null)); // pagada es final
    }

    [Fact]
    public void CargoSoloAvanzaYMontoExacto()
    {
        Assert.True(EstadoCargo.InProgress.PuedePasarA(EstadoCargo.Completed));
        Assert.False(EstadoCargo.Completed.PuedePasarA(EstadoCargo.InProgress));
        Assert.False(EstadoCargo.Failed.PuedePasarA(EstadoCargo.Completed));
        static CargoPasarela Cargo(decimal monto) => new("tr1", EstadoCargo.Completed, Dinero.Nuevo(monto));
        Assert.True(Orden().Cubre(Cargo(350m)));
        Assert.False(Orden().Cubre(Cargo(349.99m)));
        Assert.Equal(MetodoPago.Spei, EnumBd.Parse<MetodoPago>("bank_account"));
        Assert.Equal("in_progress", EstadoCargo.InProgress.Texto());
        Assert.Equal("charge_pending", EstadoCargo.ChargePending.Texto());
    }

    [Fact]
    public void MontoDeLaOrden()
    {
        static Concepto C(decimal monto, string unidad) => new(1, "Cédula", Dinero.Nuevo(monto), unidad);
        Assert.Equal(Dinero.Nuevo(1000.00m), Cobro.MontoOrden([C(969.98m, "MXN"), C(30.02m, "MXN")]));
        Assert.Throws<Conflicto>(() => Cobro.MontoOrden([]));
        Assert.Throws<Conflicto>(() => Cobro.MontoOrden([C(10m, "UMA")]));
        Assert.Throws<Conflicto>(() => Cobro.MontoOrden([C(0m, "MXN")]));
        Assert.Equal("OP-1-3", Cobro.OrderIdIntento(Orden(), 2));
    }
}
