using System.Globalization;
using Catastro.Core.Catalogos;
using Catastro.Core.Tramites;
using Requisito = Catastro.Core.Catalogos.Requisito;

namespace Catastro.Core.Tests.Catalogos;

// Portadas de crates/core/src/catalogos.rs.
public class CatalogosPruebas
{
    private static DateOnly D(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public void DiasInhabilesSoloAFuturo()
    {
        var hoy = D("2026-11-13");
        Assert.Throws<Validacion>(() => DiaInhabil.Nuevo(hoy, "Feria", hoy));
        Assert.Throws<Validacion>(() => DiaInhabil.Nuevo(D("2026-12-11"), "  ", hoy));
        Assert.Throws<Validacion>(() => DiaInhabil.Nuevo(D("2026-12-12"), "Sábado", hoy));
        Assert.Throws<Validacion>(() => DiaInhabil.Nuevo(D("9999-12-31"), "Error de captura", hoy));
        Assert.Throws<Validacion>(() => DiaInhabil.Nuevo(D("2028-11-14"), "Más de dos años", hoy));
        DiaInhabil.Nuevo(D("2028-11-13"), "Justo dos años", hoy);
        Assert.Equal("Día de la Virgen", DiaInhabil.Nuevo(D("2026-12-11"), " Día  de la Virgen ", hoy).Motivo);
        Assert.Throws<Conflicto>(() => ReglasCatalogos.PuedeQuitarDia(D("2026-11-02"), hoy));
        ReglasCatalogos.PuedeQuitarDia(D("2026-12-12"), hoy);
    }

    [Fact]
    public void PeriodoInhabilGuardaSoloDiasEntreSemana()
    {
        var hoy = D("2026-12-12");
        var p = PeriodoInhabil.Nuevo(D("2026-12-21"), D("2027-01-03"), " Vacaciones  del personal ", hoy);
        Assert.Equal("Vacaciones del personal", p.Motivo);
        Assert.Equal(10, p.Dias.Count);
        Assert.All(p.Dias, d => Assert.NotEqual(DayOfWeek.Saturday, d.Fecha.DayOfWeek));
        Assert.All(p.Dias, d => Assert.NotEqual(DayOfWeek.Sunday, d.Fecha.DayOfWeek));
        Assert.Equal((D("2026-12-21"), D("2027-01-01")), (p.Dias[0].Fecha, p.Dias[^1].Fecha));
        Assert.Single(PeriodoInhabil.Nuevo(D("2026-12-14"), D("2026-12-14"), "Un solo día", hoy).Dias);
    }

    [Fact]
    public void PeriodoInhabilRechazaRangosInvalidos()
    {
        var hoy = D("2026-12-12");
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(D("2026-12-22"), D("2026-12-21"), "Al revés", hoy));
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(hoy, D("2026-12-20"), "Desde hoy", hoy));
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(D("2026-12-14"), D("2026-12-16"), " ", hoy));
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(D("2026-12-19"), D("2026-12-20"), "Fin de semana", hoy));
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(D("2028-12-11"), D("2028-12-13"), "Pasa de dos años", hoy));
        Assert.Throws<Validacion>(() => PeriodoInhabil.Nuevo(D("2026-12-14"), D("2027-01-14"), "Treinta y dos días", hoy));
        Assert.Equal(23, PeriodoInhabil.Nuevo(D("2026-12-14"), D("2027-01-13"), "Treinta y un días", hoy).Dias.Count);
    }

    [Fact]
    public void TipoDocumentoYRequisito()
    {
        var t = TipoDocumento.Nuevo(" comprobante_domicilio ", "Comprobante de domicilio", AplicaA.Ambas, false, null, 90);
        Assert.Equal("COMPROBANTE_DOMICILIO", t.Clave);
        Assert.Throws<Validacion>(() => TipoDocumento.Nuevo("1INE", "Algo válido", AplicaA.Ambas, false, null, null));
        Assert.Throws<Validacion>(() => TipoDocumento.Nuevo("INE", "Algo válido", AplicaA.Ambas, false, null, 0));
        var r = Requisito.Nuevo(TipoTramite.Cedula, "ine", AplicaA.Ambas, true, "  ");
        Assert.Equal(("INE", (AplicaA?)null, (string?)null), (r.Documento, r.TipoPersona, r.Condicion));
    }
}
