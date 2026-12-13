using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public sealed class PlantaConstruidaPruebas
{
    [Fact]
    public void LaPlantaEsElAreaEntreNiveles()
    {
        Assert.Equal(40m, PlantaConstruida.Planta([(60m, 2), (10m, 1)]));
        Assert.Equal(0m, PlantaConstruida.Planta([]));
    }

    [Fact]
    public void CabeHastaLaSuperficieConUnoPorCientoDeMargen()
    {
        Assert.Null(PlantaConstruida.PorQueNoCabe(49.93m, [(25.19m, 1)]));
        // Dos plantas de 49.93 m² en un lote de 49.93 m²: cabe.
        Assert.Null(PlantaConstruida.PorQueNoCabe(49.93m, [(99.86m, 2)]));
        Assert.Null(PlantaConstruida.PorQueNoCabe(100m, [(101m, 1)]));
        Assert.Null(PlantaConstruida.PorQueNoCabe(0m, [(500m, 1)]));
    }

    [Fact]
    public void NoCabeSiLaPlantaPasaElTerreno()
    {
        var motivo = PlantaConstruida.PorQueNoCabe(49.93m, [(99_999m, 1)]);
        Assert.NotNull(motivo);
        Assert.Contains("99,999.00 m² de planta", motivo, StringComparison.Ordinal);
        Assert.Contains("49.93 m²", motivo, StringComparison.Ordinal);
        Assert.NotNull(PlantaConstruida.PorQueNoCabe(100m, [(60m, 1), (50m, 1)]));
    }
}
