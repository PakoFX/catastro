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
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOrden.Cancelar("x"), A(Rol.Director))); // pendiente: solo el sistema
        // RF-COB-01: lo propuesto lo autoriza o cancela (con motivo) el Director.
        var p = Orden() with { };
        p = new OrdenPago(p.Id, p.TramiteId, p.OrderId, p.Monto, p.FechaLimite, EstadoOrdenPago.PorAutorizar);
        Assert.Throws<Prohibido>(() => p.Aplicar(new EventoOrden.Autorizar(), A(Rol.Gestor)));
        Assert.Throws<Validacion>(() => p.Aplicar(new EventoOrden.Cancelar(" "), A(Rol.Director)));
        Assert.Throws<TransicionInvalida>(() => p.Aplicar(new EventoOrden.CargoCompletado(), null)); // sin autorizar no se paga
        p.Aplicar(new EventoOrden.Autorizar(), A(Rol.Director));
        Assert.Equal(EstadoOrdenPago.Pendiente, p.Estado);
        o.Aplicar(new EventoOrden.CargoCompletado(), null);
        Assert.Equal(EstadoOrdenPago.Pagada, o.Estado);
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOrden.Expirar(), null)); // pagada es final
    }

    [Fact]
    public void Rf_Cob_01_ElServidorCalculaLosRenglones()
    {
        Concepto[] tarifas = [new(1, "Plano", Dinero.Nuevo(500m), "MXN"), new(2, "Extra", Dinero.Nuevo(50m), "MXN")];
        var r = Cobro.Renglones(tarifas, [new RenglonCobro(1, 1), new RenglonCobro(2, 3)]);
        Assert.Equal(650m, Cobro.MontoOrden(r).ComoDecimal);
        Assert.Equal("Extra × 3", r[1].Descripcion);
        Assert.Throws<Validacion>(() => Cobro.Renglones(tarifas, []));
        Assert.Throws<Validacion>(() => Cobro.Renglones(tarifas, [new RenglonCobro(1, 1), new RenglonCobro(1, 1)]));
        Assert.Throws<Validacion>(() => Cobro.Renglones(tarifas, [new RenglonCobro(9, 1)]));
        Assert.Throws<Validacion>(() => Cobro.Renglones(tarifas, [new RenglonCobro(1, 0)]));
    }

    /// <summary>#1119: el Gestor escribe el importe; lo que se cobra por bloque de superficie sigue con cantidad.</summary>
    [Fact]
    public void Mig_1119_ElGestorEscribeElImporteSalvoEnLoQueSeCobraPorBloque()
    {
        Concepto[] tarifas = [new(1, "Fusión", Dinero.Nuevo(500m), "MXN"), new(2, "Cada 100 m²", Dinero.Nuevo(50m), "MXN") { BloqueM2 = 100m }];
        Assert.False(Cobro.PorUnidad(tarifas[0]));
        Assert.True(Cobro.PorUnidad(tarifas[1]));
        var r = Cobro.Renglones(tarifas, [new RenglonCobro(1, 1, Dinero.Nuevo(735.50m)), new RenglonCobro(2, 2)]);
        Assert.Equal(("Fusión", 735.50m), (r[0].Descripcion, r[0].Monto.ComoDecimal));
        Assert.Equal(835.50m, Cobro.MontoOrden(r).ComoDecimal);

        string Motivo(RenglonCobro renglon) => Assert.Throws<Validacion>(() => Cobro.Renglones(tarifas, [renglon])).Message;
        Assert.Contains("se cobra por bloque", Motivo(new RenglonCobro(2, 1, Dinero.Nuevo(100m))), StringComparison.Ordinal);
        Assert.Contains("mayor que", Motivo(new RenglonCobro(1, 1, Dinero.Cero)), StringComparison.Ordinal);
        Assert.Contains("máximo", Motivo(new RenglonCobro(1, 1, Dinero.Nuevo(1_000_000m))), StringComparison.Ordinal);
        Assert.Contains("no los dos", Motivo(new RenglonCobro(1, 3, Dinero.Nuevo(100m))), StringComparison.Ordinal);
        Assert.Equal(999_999.99m, Cobro.Renglones(tarifas, [new RenglonCobro(1, 1, Cobro.ImporteMaximoRenglon)])[0].Monto.ComoDecimal);
    }

    [Fact]
    public void CargoSoloAvanzaYMontoExacto()
    {
        Assert.True(EstadoCargo.InProgress.PuedePasarA(EstadoCargo.Completed));
        Assert.True(EstadoCargo.Cancelled.PuedePasarA(EstadoCargo.Completed));
        Assert.False(EstadoCargo.Completed.PuedePasarA(EstadoCargo.InProgress));
        Assert.False(EstadoCargo.Completed.PuedePasarA(EstadoCargo.Cancelled));
        Assert.False(EstadoCargo.Failed.PuedePasarA(EstadoCargo.Completed));
        Assert.False(EstadoCargo.Refunded.PuedePasarA(EstadoCargo.Completed));
        Assert.False(EstadoCargo.Cancelled.PuedePasarA(EstadoCargo.InProgress));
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
