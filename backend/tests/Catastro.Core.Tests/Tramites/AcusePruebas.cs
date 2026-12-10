using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class AcusePruebas
{
    [Fact]
    public void Rf_Tra_03_SoloCedulaYConstanciaLlevanAcuse()
    {
        Assert.True(TipoTramite.Cedula.LlevaAcuse());
        Assert.True(TipoTramite.NoAdeudo.LlevaAcuse());
        Assert.All(
            Enum.GetValues<TipoTramite>().Where(t => t is not (TipoTramite.Cedula or TipoTramite.NoAdeudo)),
            t => Assert.False(t.LlevaAcuse()));
    }

    [Fact]
    public void Rf_Tra_03_FolioDelAcuseEsElDelTramite() =>
        Assert.Equal("ACU-CAT-2026-000123", Acuses.Folio("CAT-2026-000123"));
}
