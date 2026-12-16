using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Tramites;

// BPMN G7 y D2: el Gestor captura la cédula y la envía a firma; el Director se la devuelve con motivo.
public class CedulaG7Pruebas
{
    private static Actor A(long id, Rol rol) => new(new UsuarioId(id), new PersonaId(id), rol);

    private static readonly Actor Gestor = A(30, Rol.Gestor);
    private static readonly Actor Director = A(40, Rol.Director);

    private static Tramite T(EstadoTramite estado, TipoTramite tipo = TipoTramite.Cedula) => new()
    {
        Id = new TramiteId(1),
        Folio = "CAT-2026-000001",
        Tipo = tipo,
        Estado = estado,
        SolicitanteId = new UsuarioId(10),
        TitularId = new PersonaId(10),
        FechaLimite = new DateOnly(2026, 12, 31),
        Version = 1,
    };

    [Fact]
    public void ElGestorEnviaAFirmaLaCedulaPagadaOExenta()
    {
        foreach (var estado in new[] { EstadoTramite.Pagado, EstadoTramite.EnRevision })
        {
            var t = T(estado);
            var c = t.Transicionar(EventoTramite.EnviarAFirma, Gestor, null);
            Assert.Equal((estado, EstadoTramite.PorAutorizar), (c.De, c.A));
            Assert.Equal(Gestor.UsuarioId, t.AtendidoPor); // así ya no puede firmarla él
        }
    }

    [Fact]
    public void SoloElGestorEnviaYSoloLaCedula()
    {
        Assert.Throws<Prohibido>(() => T(EstadoTramite.Pagado).Transicionar(EventoTramite.EnviarAFirma, Director, null));
        Assert.Throws<Conflicto>(() => T(EstadoTramite.Pagado, TipoTramite.NoAdeudo).Transicionar(EventoTramite.EnviarAFirma, Gestor, null));
        Assert.Throws<TransicionInvalida>(() => T(EstadoTramite.PorPagar).Transicionar(EventoTramite.EnviarAFirma, Gestor, null));
        // Un Gestor que tramitó a su nombre no envía su propia cédula.
        var propia = T(EstadoTramite.Pagado);
        propia.SolicitanteId = Gestor.UsuarioId;
        Assert.Throws<SeparacionFunciones>(() => propia.Transicionar(EventoTramite.EnviarAFirma, Gestor, null));
    }

    [Fact]
    public void ElDirectorDevuelveLaCedulaAlGestorConMotivo()
    {
        Assert.Throws<Validacion>(() => T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.DevolverAlGestor, Director, " "));
        Assert.Throws<Prohibido>(() => T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.DevolverAlGestor, Gestor, "motivo"));
        Assert.Throws<Conflicto>(() => T(EstadoTramite.PorAutorizar, TipoTramite.NoAdeudo).Transicionar(EventoTramite.DevolverAlGestor, Director, "motivo"));

        var pagada = T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.DevolverAlGestor, Director, " La superficie no coincide ");
        Assert.Equal((EstadoTramite.Pagado, "La superficie no coincide"), (pagada.A, pagada.Motivo));
        Assert.Equal(EstadoTramite.EnRevision, T(EstadoTramite.PorAutorizar).Transicionar(EventoTramite.DevolverAlGestorExento, Director, "motivo").A);
    }

    [Fact]
    public void LoYaPagadoQueSeCorrigioVuelveAFirmaSinCobro()
    {
        var t = T(EstadoTramite.EnRevision, TipoTramite.NoAdeudo);
        Assert.Equal(EstadoTramite.PorAutorizar, t.Transicionar(EventoTramite.AprobarPagado, Gestor, null).A);
        Assert.Equal(Gestor.UsuarioId, t.AtendidoPor);
        Assert.Throws<Prohibido>(() => T(EstadoTramite.EnRevision).Transicionar(EventoTramite.AprobarPagado, Director, null));
    }

    [Fact]
    public void LaConstanciaPagadaSeEmiteSolaSinFirmaDelDirector()
    {
        // #1068: el sistema la emite al confirmarse el pago; nadie la autoriza.
        var t = T(EstadoTramite.Pagado, TipoTramite.NoAdeudo);
        var c = t.Transicionar(EventoTramite.EmitirAlPagar, null, null);
        Assert.Equal((EstadoTramite.Pagado, EstadoTramite.Emitido), (c.De, c.A));
        Assert.Null(t.AutorizadoPor);
        Assert.Null(c.UsuarioId);
        // Solo el sistema, solo la constancia y solo ya pagada.
        Assert.Throws<Prohibido>(() => T(EstadoTramite.Pagado, TipoTramite.NoAdeudo).Transicionar(EventoTramite.EmitirAlPagar, Director, null));
        Assert.Throws<Conflicto>(() => T(EstadoTramite.Pagado).Transicionar(EventoTramite.EmitirAlPagar, null, null));
        Assert.Throws<TransicionInvalida>(() => T(EstadoTramite.PorPagar, TipoTramite.NoAdeudo).Transicionar(EventoTramite.EmitirAlPagar, null, null));
        // Con adeudo o sin clave sigue a la firma del Director.
        Assert.Equal(EstadoTramite.PorAutorizar, T(EstadoTramite.Pagado, TipoTramite.NoAdeudo).Transicionar(EventoTramite.PasarAAutorizacion, null, null).A);
    }
}
