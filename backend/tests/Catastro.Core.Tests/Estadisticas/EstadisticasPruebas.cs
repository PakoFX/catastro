using Catastro.Core.Estadisticas;

namespace Catastro.Core.Tests.Estadisticas;

// Portadas de crates/core/src/estadisticas.rs.
public class EstadisticasPruebas
{
    private static CoberturaColonia Colonia(string nombre, long predios, long[] con) =>
        new(null, nombre, new Cobertura(predios, con));

    [Fact]
    public void Rf_Est_01_TotalPorcentajesYOrden()
    {
        var r = ReporteServicios.Nuevo(
            [
                Colonia("Allende", 4, [1, 0, 0, 0, 4, 0, 0, 0, 0]),
                Colonia("Centro", 6, [6, 6, 6, 6, 6, 6, 6, 6, 6]),
            ],
            [
                new CalleServicios("Aldama", "Centro", 6, 9),
                new CalleServicios("Río", "Allende", 4, 1),
            ]);
        Assert.Equal(10, r.Total.Predios);
        Assert.Equal(70.0, r.Total.Porcentaje(Servicio.AguaPotable));
        Assert.Equal("Centro", r.Colonias[0].Colonia); // mejor cobertura primero
        Assert.Equal(25.0, r.Colonias[1].Cobertura.Porcentaje(Servicio.AguaPotable));
        Assert.Equal("Río", r.Calles[0].Calle); // menos servicios primero
        Assert.Equal(1, r.CallesBajoUmbral());
        Assert.Equal(0.0, new Cobertura().Porcentaje(Servicio.Pavimento));
    }

    [Theory]
    [InlineData(0, GrupoAdeudoPredial.AlCorriente, "Al corriente")]
    [InlineData(1, GrupoAdeudoPredial.Vencidos, "Vencidos (< 1 año)")]
    [InlineData(5, GrupoAdeudoPredial.Vencidos, "Vencidos (< 1 año)")]
    [InlineData(6, GrupoAdeudoPredial.UnAnio, "1 año")]
    [InlineData(11, GrupoAdeudoPredial.UnAnio, "1 año")]
    [InlineData(12, GrupoAdeudoPredial.DosAnios, "2 a 4 años")]
    [InlineData(29, GrupoAdeudoPredial.DosAnios, "2 a 4 años")]
    [InlineData(30, GrupoAdeudoPredial.CincoAnios, "5 años")]
    [InlineData(35, GrupoAdeudoPredial.CincoAnios, "5 años")]
    public void Rf_Est_04_ClasificaGrupoPorAntiguedadEnBimestres(int antiguedad, GrupoAdeudoPredial esperado, string etiqueta)
    {
        var grupo = GruposAdeudoPredial.Clasificar(antiguedad);
        Assert.Equal(esperado, grupo);
        Assert.Equal(etiqueta, grupo.Etiqueta());
    }
}
