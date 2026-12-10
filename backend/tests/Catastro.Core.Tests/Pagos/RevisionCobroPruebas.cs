using Catastro.Core.Pagos;

namespace Catastro.Core.Tests.Pagos;

/// <summary>#490: el detector de discrepancias del cobro solo sugiere; estas pruebas fijan cuándo avisa y qué dice.</summary>
public class RevisionCobroPruebas
{
    [Fact]
    public void Pak_24_AvisaSiElTrazoMideMuchoMasQueLaEscritura()
    {
        var a = Assert.Single(RevisionCobro.Avisos(123m, 1208.33m, null, null));
        Assert.Equal("superficie", a.Clave);
        Assert.Equal("El lote trazado mide 1,208.33 m², 9.8 veces los 123.00 m² de la escritura. Revisa el trazo antes de autorizar.", a.Mensaje);
    }

    [Theory]
    [InlineData(200, 260, "30 % más que")]
    [InlineData(200, 100, "50 % menos que")]
    public void Pak_24_DiceCuantoMasOMenosMide(int declarada, int trazada, string texto)
    {
        Assert.Contains(texto, Assert.Single(RevisionCobro.Avisos(declarada, trazada, null, null)).Mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void Pak_24_NoAvisaDentroDeLaToleranciaNiSinDatos()
    {
        Assert.Empty(RevisionCobro.Avisos(200m, 240m, 2, 2));
        Assert.Empty(RevisionCobro.Avisos(null, 1208m, null, null));
        Assert.Empty(RevisionCobro.Avisos(123m, null, 3, null));
    }

    [Fact]
    public void Pak_24_ExplicaAlCiudadanoPorQueSeLeCobraLaDiferencia()
    {
        Assert.Equal(
            "Catastro midió tu terreno y tiene 1,208.33 m²; tu escritura dice 123 m². El plano catastral incluye hasta 1,000 m² "
            + "y cada 100 m² de más se cobran aparte: por eso se cobran 3 bloques más, que no estaban en tu primer pago. "
            + "Cuando lo pagues, la Dirección de Catastro podrá autorizar tu alta. "
            + "Tienes 15 días hábiles para pagarlo; si no, tu trámite vence y lo que ya pagaste no se devuelve.",
            RevisionCobro.Explicacion(new DiferenciaSuperficie(123m, 1208.33m, 1000m, 100m, 3)));
        Assert.Contains("tiene 1,100 m². El plano", RevisionCobro.Explicacion(new DiferenciaSuperficie(null, 1100m, 1000m, 100m, 1)), StringComparison.Ordinal);
        Assert.Contains("se cobra 1 bloque más, que no estaba", RevisionCobro.Explicacion(new DiferenciaSuperficie(null, 1100m, 1000m, 100m, 1)), StringComparison.Ordinal);
        Assert.Null(RevisionCobro.Explicacion(new DiferenciaSuperficie(123m, 900m, 1000m, 100m, 0)));
        Assert.Null(RevisionCobro.Explicacion(null));
    }

    [Fact]
    public void Pak_24_AvisaSiLosBloquesNoSonLosDelTrazoActual()
    {
        var a = Assert.Single(RevisionCobro.Avisos(1000m, 1100m, 3, 1));
        Assert.Equal("bloques", a.Clave);
        Assert.Equal("El cobro trae 3 bloques de superficie adicional, pero con el trazo actual serían 1. Puede que se haya calculado con otro trazo.", a.Mensaje);
    }
}
