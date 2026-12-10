using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

public class PlazosPruebas
{
    private static Tramite T(EstadoTramite estado) => new()
    {
        Id = new TramiteId(1),
        Folio = "CAT-2026-000001",
        Tipo = TipoTramite.Cedula,
        Estado = estado,
        SolicitanteId = new UsuarioId(10),
        TitularId = new PersonaId(10),
        FechaLimite = new DateOnly(2026, 12, 31),
        Version = 1,
    };

    [Fact]
    public void Dio_5_ElSistemaPasaAObservacionesSiVenceUnDocumentoEnRevision()
    {
        var t = T(EstadoTramite.EnRevision);
        var cambio = t.Transicionar(EventoTramite.VencerDocumento, null, "Venció «Último recibo de predial pagado»; súbelo de nuevo");
        Assert.Equal((EstadoTramite.EnRevision, EstadoTramite.Observaciones, (UsuarioId?)null), (cambio.De, cambio.A, cambio.UsuarioId));
        // Solo el sistema, y solo desde revisión.
        Assert.Throws<Prohibido>(() => T(EstadoTramite.EnRevision).Transicionar(EventoTramite.VencerDocumento, new Actor(new UsuarioId(2), new PersonaId(2), Rol.Gestor), "x"));
        Assert.Throws<TransicionInvalida>(() => T(EstadoTramite.PorPagar).Transicionar(EventoTramite.VencerDocumento, null, "x"));
    }

    [Fact]
    public void Dio_5_ElPlazoDeObservacionesLoVenceElSistema()
    {
        var cambio = T(EstadoTramite.Observaciones).Transicionar(EventoTramite.VencerPlazo, null, "Venció el plazo");
        Assert.Equal(EstadoTramite.Vencido, cambio.A);
        Assert.True(EstadoTramite.Vencido.Avisable()); // y lleva su correo
    }

    [Fact]
    public void Pak_24_LaDiferenciaSinPagarLaVenceElSistema()
    {
        // #490: el alta por autorizar vence si no pagó la diferencia; solo el sistema lo hace.
        var cambio = T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.VencerDiferencia, null, "Venció el plazo");
        Assert.Equal(EstadoTramite.Vencido, cambio.A);
        Assert.Equal(15, PlazosExpediente.PlazoDiferencia);
        Assert.Throws<Prohibido>(() => T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.VencerDiferencia, new Actor(new UsuarioId(2), new PersonaId(2), Rol.Director), "x"));
        Assert.Throws<TransicionInvalida>(() => T(EstadoTramite.PorPagar).Transicionar(EventoTramite.VencerDiferencia, null, "x"));
    }

    [Fact]
    public void Dio_5_LaVigenciaEsElUltimoDiaValido()
    {
        var ultimo = new DateOnly(2026, 12, 10);
        Assert.False(PlazosExpediente.Vencio(ultimo, ultimo));
        Assert.True(PlazosExpediente.Vencio(ultimo, ultimo.AddDays(1)));
    }

    [Fact]
    public void Dio_5_LasRevisionesSeProgramanALaMedianocheDeCoatzacoalcos()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 6, 0, 0, TimeSpan.Zero), PlazosExpediente.InicioDelDia(new DateOnly(2026, 12, 11)));
        // 23:30 del 10 en Coatzacoalcos ya es el 11 en UTC: cuenta como el 10.
        Assert.Equal(new DateOnly(2026, 12, 10), PlazosExpediente.DiaLocal(new DateTimeOffset(2026, 12, 11, 5, 30, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData(EstadoTramite.Recibido, true)]
    [InlineData(EstadoTramite.EnRevision, true)]
    [InlineData(EstadoTramite.Observaciones, true)]
    [InlineData(EstadoTramite.PorPagar, false)]
    [InlineData(EstadoTramite.Emitido, false)]
    [InlineData(EstadoTramite.Cancelado, false)]
    public void Dio_5_LaVigenciaSoloCuentaMientrasSeArmaElExpediente(EstadoTramite estado, bool cuenta) =>
        Assert.Equal(cuenta, PlazosExpediente.RevisaVigencias(estado));
}
