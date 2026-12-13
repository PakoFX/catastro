using Catastro.Core.Cuentas;

namespace Catastro.Core.Tests.Cuentas;

/// <summary>#914 (RF-CTA-14): el motivo con que se pide la baja de la cuenta.</summary>
public class SolicitudBajaPruebas
{
    [Fact]
    public void Rf_Cta_14_ElMotivoSeLimpiaYTieneLimites()
    {
        Assert.Equal("Ya no uso mi cuenta", ReglasSolicitudBaja.Motivo("  Ya   no uso\tmi cuenta \n"));
        Assert.Equal("motivo", Assert.Throws<Validacion>(() => ReglasSolicitudBaja.Motivo("corto")).Campo);
        Assert.Throws<Validacion>(() => ReglasSolicitudBaja.Motivo(null));
        Assert.Throws<Validacion>(() => ReglasSolicitudBaja.Motivo(new string('a', ReglasSolicitudBaja.MotivoMaximo + 1)));
        Assert.Equal(ReglasSolicitudBaja.MotivoMaximo, ReglasSolicitudBaja.Motivo(new string('a', ReglasSolicitudBaja.MotivoMaximo)).Length);
    }

    [Fact]
    public void Rf_Cta_14_LosTramitesAbiertosSeNombranPorFolio()
    {
        Assert.Contains("CAT-1, CAT-2", ReglasSolicitudBaja.TramitesAbiertos("CAT-1, CAT-2"), StringComparison.Ordinal);
    }
}
