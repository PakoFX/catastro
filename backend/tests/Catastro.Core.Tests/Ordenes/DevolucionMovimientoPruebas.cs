using Catastro.Core.Ordenes;
using Catastro.Core.Tramites;

namespace Catastro.Core.Tests.Ordenes;

// RF-CAS-04 (#236, MIG-3): el Director devuelve al Gestor una baja o un cambio de propietario; la misma orden vuelve
// a «por autorizar» cuando el Gestor la reenvía.
public class DevolucionMovimientoPruebas
{
    private static Actor A(long id, Rol rol) => new(new UsuarioId(id), new PersonaId(id), rol);

    private static readonly Actor Gestor = A(20, Rol.Gestor);
    private static readonly Actor Director = A(30, Rol.Director);

    private static OrdenTrabajo Ot(TipoTramite tipo) => new()
    {
        Id = 1,
        TramiteId = new TramiteId(1),
        Tipo = tipo,
        Estado = EstadoOt.PorAutorizar,
        AbiertaPor = new UsuarioId(10),
    };

    private static Tramite T(EstadoTramite estado, TipoTramite tipo) => new()
    {
        Id = new TramiteId(1),
        Folio = "CAT-2026-000001",
        Tipo = tipo,
        Estado = estado,
        SolicitanteId = new UsuarioId(5),
        TitularId = new PersonaId(5),
        FechaLimite = new DateOnly(2026, 12, 31),
        Version = 1,
    };

    [Theory]
    [InlineData(TipoTramite.Baja)]
    [InlineData(TipoTramite.CambioPropietario)]
    public void ElDirectorDevuelveYElGestorReenviaLaMismaOrden(TipoTramite tipo)
    {
        var o = Ot(tipo);
        Assert.Throws<Validacion>(() => o.Aplicar(new EventoOt.Devolver(" "), Director, false));
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOt.Devolver("La escritura no se lee"), Gestor, false));
        o.Aplicar(new EventoOt.Devolver(" La escritura no se lee "), Director, false);
        Assert.Equal((EstadoOt.Devuelta, "La escritura no se lee"), (o.Estado, o.Observaciones));

        // Devuelta no se autoriza ni se devuelve otra vez; solo el Gestor la reenvía.
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOt.Autorizar(), Director, false));
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOt.Devolver("otra vez"), Director, false));
        Assert.Throws<Prohibido>(() => o.Aplicar(new EventoOt.Reenviar(), Director, false));
        o.Aplicar(new EventoOt.Reenviar(), Gestor, false);
        Assert.Equal(EstadoOt.PorAutorizar, o.Estado);
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOt.Reenviar(), Gestor, false));

        o.Aplicar(new EventoOt.Autorizar(), Director, false);
        Assert.Equal(EstadoOt.Cerrada, o.Estado);
    }

    [Fact]
    public void SinTrazoNoSeRegresaAlEditorYLoTrazadoNoSeDevuelveAlGestor()
    {
        Assert.Throws<Conflicto>(() => Ot(TipoTramite.Baja).Aplicar(new EventoOt.Regresar("Corrige"), Director, false));
        Assert.Throws<Conflicto>(() => Ot(TipoTramite.CambioPropietario).Aplicar(new EventoOt.Regresar("Corrige"), Director, false));
        foreach (var tipo in new[] { TipoTramite.Alta, TipoTramite.Fusion, TipoTramite.Subdivision, TipoTramite.CambioZona })
        {
            Assert.Throws<Conflicto>(() => Ot(tipo).Aplicar(new EventoOt.Devolver("Corrige"), Director, true));
        }
    }

    [Fact]
    public void ElTramiteVuelveConElGestorYSeReenviaSinOtroCobro()
    {
        // Baja (gratis) y lo exento: a revisión. Cambio de propietario pagado: a «pagado».
        Assert.Equal(EstadoTramite.EnRevision, T(EstadoTramite.PorAutorizar, TipoTramite.Baja).Transicionar(EventoTramite.DevolverAlGestorExento, Director, "motivo").A);
        Assert.Equal(EstadoTramite.Pagado, T(EstadoTramite.PorAutorizar, TipoTramite.CambioPropietario).Transicionar(EventoTramite.DevolverAlGestor, Director, "motivo").A);
        Assert.Throws<Conflicto>(() => T(EstadoTramite.PorAutorizar, TipoTramite.Alta).Transicionar(EventoTramite.DevolverAlGestor, Director, "motivo"));

        // Ya pagado, el Gestor pide un documento al solicitante; corregido, lo reenvía a «por autorizar».
        Assert.Equal(EstadoTramite.Observaciones, T(EstadoTramite.Pagado, TipoTramite.CambioPropietario).Transicionar(EventoTramite.Observar, Gestor, "Falta un documento").A);
        Assert.Equal(EstadoTramite.PorAutorizar, T(EstadoTramite.EnRevision, TipoTramite.CambioPropietario).Transicionar(EventoTramite.EnviarAFirma, Gestor, null).A);
        Assert.Equal(EstadoTramite.PorAutorizar, T(EstadoTramite.EnRevision, TipoTramite.Baja).Transicionar(EventoTramite.EnviarAFirma, Gestor, null).A);
    }

    [Fact]
    public void SiElTramiteVenceLaOrdenDevueltaSeCancela()
    {
        var o = Ot(TipoTramite.Baja);
        Assert.Throws<TransicionInvalida>(() => o.CancelarPorVencimiento("Venció el plazo")); // solo la devuelta
        o.Aplicar(new EventoOt.Devolver("La identificación no coincide"), Director, false);
        Assert.Throws<Validacion>(() => o.CancelarPorVencimiento(" "));
        o.CancelarPorVencimiento("Venció el plazo de 15 días hábiles para corregir las observaciones");
        Assert.Equal((EstadoOt.Cancelada, "Venció el plazo de 15 días hábiles para corregir las observaciones"), (o.Estado, o.Observaciones));
        Assert.Throws<TransicionInvalida>(() => o.Aplicar(new EventoOt.Reenviar(), Gestor, false));
    }

    [Fact]
    public void Pak_24_SiElAltaVencePorNoPagarLaDiferenciaSuOrdenSeCancela()
    {
        // #490: solo la orden enviada a autorizar, y con motivo.
        var o = Ot(TipoTramite.Alta);
        Assert.Equal(EstadoOt.PorAutorizar, o.Estado);
        Assert.Throws<Validacion>(() => o.CancelarPorFaltaDePago(" "));
        o.CancelarPorFaltaDePago("Venció el plazo de 15 días hábiles para pagar la diferencia");
        Assert.Equal(EstadoOt.Cancelada, o.Estado);
        Assert.Throws<TransicionInvalida>(() => o.CancelarPorFaltaDePago("otra vez"));
    }
}
