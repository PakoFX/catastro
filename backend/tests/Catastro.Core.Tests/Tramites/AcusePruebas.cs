using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class AcusePruebas
{
    [Fact]
    public void Rf_Tra_03_LasSolicitudesLlevanAcuseYLoDeOficioNo()
    {
        // #677: alta, cambio de propietario y movimientos también llevan acuse.
        TipoTramite[] conAcuse = [TipoTramite.Cedula, TipoTramite.NoAdeudo, TipoTramite.Alta, TipoTramite.CambioPropietario,
            TipoTramite.Fusion, TipoTramite.Subdivision, TipoTramite.Baja];
        Assert.All(conAcuse, t => Assert.True(t.LlevaAcuse(), t.ToString()));
        Assert.All(Enum.GetValues<TipoTramite>().Except(conAcuse), t => Assert.False(t.LlevaAcuse(), t.ToString()));
    }

    [Fact]
    public void Rf_Tra_03_FolioDelAcuseEsElDelTramite() =>
        Assert.Equal("ACU-CAT-2026-000123", Acuses.Folio("CAT-2026-000123"));
}
