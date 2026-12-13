using Catastro.Core.Administracion;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Tests.Administracion;

public sealed class ReglasTarifaPruebas
{
    private static readonly DateOnly Hoy = new(2026, 12, 11);

    private static Tarifa T(long id, string desde, string? hasta = null, string concepto = "Cédula", TipoTramite tipo = TipoTramite.Cedula) =>
        new(id, tipo, concepto, Dinero.Parse("100.00"), UnidadCobro.Pesos, DateOnly.Parse(desde), hasta is null ? null : DateOnly.Parse(hasta));

    [Fact]
    public void AgrupaUnRenglonPorConceptoConLaVigenteYLaProgramada()
    {
        var c = ConceptoTarifa.Agrupar(
            [T(1, "2026-01-01", "2027-01-01"), T(2, "2027-01-01"), T(3, "2026-02-01", "2026-06-01", "Constancia", TipoTramite.NoAdeudo), T(4, "2025-01-01", "2026-01-01")],
            Hoy);
        Assert.Equal(2, c.Count);
        var cedula = c.Single(x => x.Concepto == "Cédula");
        Assert.Equal((1L, 2L, 2L, 3), (cedula.Vigente!.Id, cedula.Programada!.Id, cedula.Ultima.Id, cedula.Versiones));
        var retirada = c.Single(x => x.Concepto == "Constancia");
        Assert.Null(retirada.Vigente);
        Assert.Null(retirada.Programada);
        Assert.Equal(DateOnly.Parse("2026-06-01"), retirada.Ultima.Hasta);
    }

    [Fact]
    public void SoloSeEditaLaVersionProgramada()
    {
        Assert.Throws<Conflicto>(() => ReglasTarifa.ValidarEdicion(T(1, "2026-12-11"), null, Dinero.Parse("1"), Hoy.AddDays(5), Hoy));
        Assert.Throws<Conflicto>(() => ReglasTarifa.ValidarEdicion(T(1, "2026-01-01"), null, Dinero.Parse("1"), Hoy.AddDays(5), Hoy));
        ReglasTarifa.ValidarEdicion(T(2, "2027-01-01"), T(1, "2026-01-01", "2027-01-01"), Dinero.Parse("400"), Hoy.AddDays(1), Hoy);
        // Con una versión anterior vigente, hoy ya se cobra con su precio: la corrección empieza mañana como pronto.
        var hoyMismo = Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(T(2, "2027-01-01"), T(1, "2026-01-01", "2027-01-01"), Dinero.Parse("400"), Hoy, Hoy));
        Assert.Equal("vigente_desde", hoyMismo.Campo);
        // Un concepto nuevo, sin versión anterior, sí puede empezar hoy (como al publicarlo).
        ReglasTarifa.ValidarEdicion(T(2, "2027-01-01"), null, Dinero.Parse("400"), Hoy, Hoy);
    }

    [Fact]
    public void ElPrimerDiaQuedaEntreLaAnteriorYLaSiguiente()
    {
        var anterior = T(1, "2026-12-20", "2027-01-01");
        var programada = T(2, "2027-01-01", "2027-03-01");
        Assert.Equal("vigente_desde", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("1"), Hoy.AddDays(-1), Hoy)).Campo);
        Assert.Contains("20/12/2026", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("1"), new(2026, 12, 20), Hoy)).Message, StringComparison.Ordinal);
        Assert.Contains("01/03/2027", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("1"), new(2027, 3, 1), Hoy)).Message, StringComparison.Ordinal);
        ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("1"), new(2027, 2, 28), Hoy);
        Assert.Equal("monto", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("10000000000.00"), new(2027, 2, 1), Hoy)).Campo);
    }

    /// <summary>Un precio en $0 o programado en el año 9999 es un error de captura, al publicar y al corregir.</summary>
    [Fact]
    public void ElMontoEsMayorQueCeroYLaFechaDeLosProximosDosAnios()
    {
        var anterior = T(1, "2026-01-01", "2027-01-01");
        var programada = T(2, "2027-01-01");
        foreach (var monto in new[] { "0", "0.00" })
        {
            Assert.Equal("monto", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse(monto), new(2027, 2, 1), Hoy)).Campo);
            Assert.Equal("monto", Assert.Throws<Validacion>(() => NuevaTarifa.Nueva(TipoTramite.Cedula, "Cédula", Dinero.Parse(monto), UnidadCobro.Pesos, Hoy, Hoy)).Campo);
        }
        Assert.Equal("vigente_desde", Assert.Throws<Validacion>(() => ReglasTarifa.ValidarEdicion(programada, anterior, Dinero.Parse("1"), new(9999, 12, 31), Hoy)).Campo);
        Assert.Equal("vigente_desde", Assert.Throws<Validacion>(() => NuevaTarifa.Nueva(TipoTramite.Cedula, "Cédula", Dinero.Parse("1"), UnidadCobro.Pesos, Hoy.AddYears(2).AddDays(1), Hoy)).Campo);
        NuevaTarifa.Nueva(TipoTramite.Cedula, "Cédula", Dinero.Parse("0.01"), UnidadCobro.Pesos, Hoy.AddYears(2), Hoy);
    }

    [Fact]
    public void PonerleFinPideConfirmarQueElConceptoSeRetira()
    {
        var e = Assert.Throws<Validacion>(() => ReglasTarifa.ValidarFin(T(1, "2026-01-01"), new(2026, 12, 31), retirar: false));
        Assert.Equal("retirar", e.Campo);
        Assert.Contains("01/01/2027", e.Message, StringComparison.Ordinal);
        ReglasTarifa.ValidarFin(T(1, "2026-01-01"), new(2026, 12, 31), retirar: true);
    }
}
