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

    [Fact]
    public void Issue_1140_ElEstadoDelAcuseSaleDeSuTrabajo()
    {
        var acuse = new AcuseTramite("ACU-CAT-2026-000123", Guid.CreateVersion7(), "emitidos/acuses/x.pdf");
        Assert.Equal(EstadoAcuse.Listo, Acuses.Estado(acuse, new TrabajoAcuse(Terminado: true, ConError: true)));
        Assert.Equal(EstadoAcuse.SinAcuse, Acuses.Estado(null, null)); // #864: trámites anteriores al acuse
        Assert.Equal(EstadoAcuse.Preparando, Acuses.Estado(null, new TrabajoAcuse(Terminado: false, ConError: false)));
        // Un error, aunque le queden reintentos, ya se avisa: no se deja «Preparando…» media hora.
        Assert.Equal(EstadoAcuse.Fallido, Acuses.Estado(null, new TrabajoAcuse(Terminado: false, ConError: true)));
        // Descartado por el Administrador: salió de la cola sin acuse.
        Assert.Equal(EstadoAcuse.Fallido, Acuses.Estado(null, new TrabajoAcuse(Terminado: true, ConError: false)));
        Assert.Equal(["listo", "preparando", "fallido", "sin_acuse"],
            new[] { EstadoAcuse.Listo, EstadoAcuse.Preparando, EstadoAcuse.Fallido, EstadoAcuse.SinAcuse }.Select(e => e.Texto()));
    }
}
