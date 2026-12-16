namespace Catastro.Core.Tramites;

// Trámites: máquina de estados (ERS §8.1), separación de funciones (§4.2), días hábiles
// (RF-TRA-04) y vigencias (RF-TRA-08). Portado de crates/core/src/tramites.rs.

/// <summary>Lo que le pasa a un trámite. Cada evento dice quién puede dispararlo.</summary>
public enum EventoTramite
{
    /// <summary>Solo lo que abre el Gestor de oficio (RF-MOV-10): con su documento avanza solo.</summary>
    DocumentosCompletos,

    /// <summary>DIO-11 (RF-DOC-01): el solicitante, con lo obligatorio completo, manda su expediente a revisión.</summary>
    EnviarARevision,
    Observar,
    Corregir,
    AprobarExpediente,
    AprobarExento,

    /// <summary>#986: la constancia enviada sin documentos que revisar pasa sola a pago.</summary>
    AprobarSinDocumentos,

    /// <summary>#986: lo mismo con el predio exento, que no paga: pasa a firma.</summary>
    AprobarSinDocumentosExento,
    ConfirmarPago,
    ExpirarOrden,
    PasarAAutorizacion,
    Firmar,
    Regresar,
    Rechazar,
    Cancelar,
    VencerPlazo,

    /// <summary>#490 (RF-MOV-08): el alta no pagó la diferencia por superficie en su plazo; vence sin devolución.</summary>
    VencerDiferencia,

    /// <summary>RF-MOV-02: el Director resuelve la controversia a favor del propietario.</summary>
    Denegar,

    /// <summary>RF-COB-01: el Director autoriza los cobros; el trámite queda por pagar.</summary>
    AutorizarCobros,

    /// <summary>Movimiento que abre ventanilla sin expediente (cambio de zona): directo a autorizar.</summary>
    DeOficio,

    /// <summary>RF-PAG-09: el predial no lleva expediente; nace por pagar.</summary>
    AbrirPago,

    /// <summary>RF-PAG-09: el predial pagado queda abonado.</summary>
    AplicarPredial,

    /// <summary>RF-MOV-10: con su documento, el bien exento pasa a «pagado» (sin cobro) para que el Gestor lo trace.</summary>
    AbrirExento,

    /// <summary>#702: el Gestor envía al Director el trazo del alta (también la exenta), la fusión o la subdivisión.</summary>
    EnviarTrazo,

    /// <summary>#702: el Director regresa ese trazo; vuelve con el Gestor.</summary>
    DevolverTrazo,

    /// <summary>#702: el Director rechaza el alta, la fusión o la subdivisión antes de que le envíen el trazo.</summary>
    DenegarSinTrazo,

    /// <summary>RF-MOV-10: el Gestor que abrió el bien exento lo cancela antes de enviar el trazo.</summary>
    CancelarExento,

    /// <summary>DIO-5: venció un documento aprobado mientras se revisaba; el solicitante tiene que reemplazarlo.</summary>
    VencerDocumento,

    /// <summary>#634: quien pidió la cédula o la constancia ya no ve el predio (retiraron su seguimiento o cambió el dueño).</summary>
    PerderAcceso,

    /// <summary>BPMN G7: el Gestor revisa su captura de la cédula y la envía a firma (pagada, o exenta con el expediente aprobado).</summary>
    EnviarAFirma,

    /// <summary>BPMN D2: el Director devuelve la cédula pagada al Gestor, con motivo, para corregir la captura.</summary>
    DevolverAlGestor,

    /// <summary>BPMN D2: lo mismo con la cédula exenta, que no pasó por el pago: vuelve a revisión.</summary>
    DevolverAlGestorExento,

    /// <summary>D2: el trámite ya pagado que regresó a corregir vuelve a firma sin cobrarse otra vez.</summary>
    AprobarPagado,

    /// <summary>#766: el Gestor retira el documento que pidió por error y no queda nada que corregir: vuelve a revisión.</summary>
    RetirarPeticion,

    /// <summary>#1068: la constancia pagada, con el predial al corriente, se emite sola con la firma del sistema.</summary>
    EmitirAlPagar,
}

/// <summary>Quién puede disparar un evento: el sistema, el solicitante o un rol.</summary>
public abstract record Quien
{
    /// <summary>Worker, webhook o la propia transición encadenada.</summary>
    public sealed record Sistema : Quien;

    /// <summary>El que inició el trámite (ciudadano o notaría).</summary>
    public sealed record Solicitante : Quien;

    public sealed record DelRol(Rol Rol) : Quien;
}

public static class Eventos
{
    public static string Nombre(this EventoTramite e) => e switch
    {
        EventoTramite.DocumentosCompletos => "documentos completos",
        EventoTramite.EnviarARevision => "enviar a revisión",
        EventoTramite.Observar => "observar",
        EventoTramite.Corregir => "corregir",
        EventoTramite.AprobarExpediente => "aprobar expediente",
        EventoTramite.AprobarExento => "aprobar exento",
        EventoTramite.AprobarSinDocumentos or EventoTramite.AprobarSinDocumentosExento => "aprobar sin documentos",
        EventoTramite.ConfirmarPago => "confirmar pago",
        EventoTramite.ExpirarOrden => "expirar orden",
        EventoTramite.PasarAAutorizacion => "pasar a autorización",
        EventoTramite.Firmar => "firmar",
        EventoTramite.Regresar => "regresar",
        EventoTramite.Rechazar => "rechazar",
        EventoTramite.Cancelar => "cancelar",
        EventoTramite.VencerPlazo => "vencer plazo",
        EventoTramite.VencerDiferencia => "vencer el pago de la diferencia",
        EventoTramite.Denegar => "denegar",
        EventoTramite.AutorizarCobros => "autorizar cobros",
        EventoTramite.AbrirPago => "abrir pago",
        EventoTramite.AplicarPredial => "aplicar predial",
        EventoTramite.AbrirExento => "abrir exento",
        EventoTramite.EnviarTrazo => "enviar el trazo",
        EventoTramite.DevolverTrazo => "regresar el trazo",
        EventoTramite.DenegarSinTrazo => "denegar",
        EventoTramite.CancelarExento => "cancelar",
        EventoTramite.EnviarAFirma => "enviar a firma",
        EventoTramite.DevolverAlGestor or EventoTramite.DevolverAlGestorExento => "devolver al gestor",
        EventoTramite.AprobarPagado => "aprobar ya pagado",
        EventoTramite.RetirarPeticion => "retirar la petición",
        EventoTramite.VencerDocumento => "venció un documento",
        EventoTramite.PerderAcceso => "sin acceso al predio",
        EventoTramite.EmitirAlPagar => "emitir al confirmarse el pago",
        _ => "de oficio",
    };

    /// <summary>Quién da cada paso. Todo lo autoriza el Director (ERS §14.1).</summary>
    public static Quien Quien(this EventoTramite e, TipoTramite tipo) => e switch
    {
        EventoTramite.DocumentosCompletos or EventoTramite.ConfirmarPago or EventoTramite.ExpirarOrden
            or EventoTramite.PasarAAutorizacion or EventoTramite.VencerPlazo or EventoTramite.VencerDiferencia or EventoTramite.AbrirPago
            or EventoTramite.AplicarPredial or EventoTramite.VencerDocumento
            or EventoTramite.PerderAcceso or EventoTramite.AprobarSinDocumentos or EventoTramite.AprobarSinDocumentosExento
            or EventoTramite.EmitirAlPagar => new Quien.Sistema(),
        EventoTramite.EnviarARevision or EventoTramite.Corregir or EventoTramite.Cancelar
            or EventoTramite.AbrirExento or EventoTramite.CancelarExento => new Quien.Solicitante(),
        EventoTramite.Observar or EventoTramite.AprobarExpediente or EventoTramite.AprobarExento
            or EventoTramite.Rechazar or EventoTramite.DeOficio or EventoTramite.EnviarAFirma
            or EventoTramite.AprobarPagado or EventoTramite.EnviarTrazo or EventoTramite.RetirarPeticion => new Quien.DelRol(Rol.Gestor),
        _ => new Quien.DelRol(Rol.Director),
    };

    public static bool ExigeMotivo(this EventoTramite e) =>
        e is EventoTramite.Observar or EventoTramite.Regresar or EventoTramite.Rechazar or EventoTramite.Denegar
            or EventoTramite.DevolverAlGestor or EventoTramite.DevolverAlGestorExento
            or EventoTramite.DevolverTrazo or EventoTramite.DenegarSinTrazo;
}

public static class MaquinaTramite
{
    /// <summary>La única tabla de transiciones (ERS §8.1). Lo que no está aquí es 409.</summary>
    public static EstadoTramite Aplicar(EstadoTramite estado, EventoTramite evento) => (estado, evento) switch
    {
        (EstadoTramite.Recibido, EventoTramite.DocumentosCompletos) => EstadoTramite.EnRevision,
        (EstadoTramite.Recibido, EventoTramite.EnviarARevision) => EstadoTramite.EnRevision,
        (EstadoTramite.Recibido, EventoTramite.Cancelar) => EstadoTramite.Cancelado,
        // DIO-12: solo mientras lo permita Cancelacion.Evaluar; lo comprueba el servicio.
        (EstadoTramite.EnRevision, EventoTramite.Cancelar) => EstadoTramite.Cancelado,
        (EstadoTramite.EnRevision, EventoTramite.Observar) => EstadoTramite.Observaciones,
        (EstadoTramite.EnRevision, EventoTramite.AprobarExpediente) => EstadoTramite.PorPagar,
        (EstadoTramite.EnRevision, EventoTramite.AprobarExento) => EstadoTramite.PorAutorizar,
        (EstadoTramite.EnRevision, EventoTramite.AprobarSinDocumentos) => EstadoTramite.PorPagar,
        (EstadoTramite.EnRevision, EventoTramite.AprobarSinDocumentosExento) => EstadoTramite.PorAutorizar,
        (EstadoTramite.EnRevision, EventoTramite.Rechazar) => EstadoTramite.Rechazado,
        (EstadoTramite.EnRevision, EventoTramite.AutorizarCobros) => EstadoTramite.PorPagar,
        (EstadoTramite.EnRevision, EventoTramite.Denegar) => EstadoTramite.Rechazado,
        (EstadoTramite.Observaciones, EventoTramite.Corregir) => EstadoTramite.EnRevision,
        (EstadoTramite.Observaciones, EventoTramite.RetirarPeticion) => EstadoTramite.EnRevision,
        (EstadoTramite.Observaciones, EventoTramite.VencerPlazo) => EstadoTramite.Vencido,
        // #764 (ERS §8.1): pasado el plazo de cancelación lo resuelve el Gestor con un rechazo con motivo, también aquí.
        (EstadoTramite.Observaciones or EstadoTramite.PorPagar, EventoTramite.Rechazar) => EstadoTramite.Rechazado,
        (EstadoTramite.EnRevision, EventoTramite.VencerDocumento) => EstadoTramite.Observaciones,
        // #634: antes de pagar; ya pagado lo resuelve el personal.
        (EstadoTramite.Recibido or EstadoTramite.EnRevision or EstadoTramite.Observaciones or EstadoTramite.PorPagar, EventoTramite.PerderAcceso) => EstadoTramite.Cancelado,
        (EstadoTramite.PorPagar, EventoTramite.ConfirmarPago) => EstadoTramite.Pagado,
        (EstadoTramite.PorPagar, EventoTramite.ExpirarOrden) => EstadoTramite.Vencido,
        (EstadoTramite.Pagado, EventoTramite.PasarAAutorizacion) => EstadoTramite.PorAutorizar,
        (EstadoTramite.PorAutorizar, EventoTramite.Firmar) => EstadoTramite.Emitido,
        (EstadoTramite.PorAutorizar, EventoTramite.Regresar) => EstadoTramite.Observaciones,
        (EstadoTramite.PorAutorizar, EventoTramite.Denegar) => EstadoTramite.Rechazado,
        // #490: solo el alta con una diferencia autorizada y sin pagar; lo comprueba el trabajo vencer_diferencia.
        (EstadoTramite.PorAutorizar, EventoTramite.VencerDiferencia) => EstadoTramite.Vencido,
        (EstadoTramite.Recibido, EventoTramite.DeOficio) => EstadoTramite.PorAutorizar,
        (EstadoTramite.Recibido, EventoTramite.AbrirPago) => EstadoTramite.PorPagar,
        (EstadoTramite.Pagado, EventoTramite.AplicarPredial) => EstadoTramite.Emitido,
        // #1068: solo la constancia de no adeudo; con adeudo o sin clave pasa a la firma del Director (PasarAAutorizacion).
        (EstadoTramite.Pagado, EventoTramite.EmitirAlPagar) => EstadoTramite.Emitido,
        (EstadoTramite.EnRevision, EventoTramite.AbrirExento) => EstadoTramite.Pagado,
        // #692 y #702: lo que se traza espera en «pagado» hasta que el Gestor envía el trazo. CancelarExento, solo el alta de oficio.
        (EstadoTramite.Pagado, EventoTramite.EnviarTrazo) => EstadoTramite.PorAutorizar,
        (EstadoTramite.PorAutorizar, EventoTramite.DevolverTrazo) => EstadoTramite.Pagado,
        (EstadoTramite.Pagado, EventoTramite.DenegarSinTrazo) => EstadoTramite.Rechazado,
        (EstadoTramite.Pagado, EventoTramite.CancelarExento) => EstadoTramite.Cancelado,
        (EstadoTramite.Pagado, EventoTramite.EnviarAFirma) => EstadoTramite.PorAutorizar,
        (EstadoTramite.EnRevision, EventoTramite.EnviarAFirma) => EstadoTramite.PorAutorizar,
        (EstadoTramite.PorAutorizar, EventoTramite.DevolverAlGestor) => EstadoTramite.Pagado,
        (EstadoTramite.PorAutorizar, EventoTramite.DevolverAlGestorExento) => EstadoTramite.EnRevision,
        (EstadoTramite.EnRevision, EventoTramite.AprobarPagado) => EstadoTramite.PorAutorizar,
        // RF-CAS-04 (#236): con un cambio de propietario pagado y devuelto, el Gestor pide al solicitante un documento.
        (EstadoTramite.Pagado, EventoTramite.Observar) => EstadoTramite.Observaciones,
        _ => throw new TransicionInvalida("trámite", estado.Texto(), evento.Nombre()),
    };
}

/// <summary>Lo que el repositorio persiste: nuevo estado + renglón de <c>tramite_evento</c>.</summary>
public sealed record CambioEstado(EstadoTramite De, EstadoTramite A, UsuarioId? UsuarioId, string? Motivo);

public sealed class Tramite
{
    public required TramiteId Id { get; init; }
    public required string Folio { get; init; }
    public required TipoTramite Tipo { get; set; }
    public required EstadoTramite Estado { get; set; }
    public required UsuarioId? SolicitanteId { get; set; }
    public required PersonaId TitularId { get; init; }
    public UsuarioId? AtendidoPor { get; set; }
    public UsuarioId? AutorizadoPor { get; set; }
    public required DateOnly FechaLimite { get; init; }

    /// <summary>Bloqueo optimista.</summary>
    public required int Version { get; init; }

    /// <summary>Valida quién, separación de funciones y la transición; muta el trámite. <c>actor = null</c> es el sistema.</summary>
    public CambioEstado Transicionar(EventoTramite evento, Actor? actor, string? motivo)
    {
        var permitido = (evento.Quien(Tipo), actor) switch
        {
            (Quien.Sistema, null) => true,
            (Quien.Solicitante, { } x) => x.UsuarioId == SolicitanteId,
            (Quien.DelRol r, { } x) => x.Rol == r.Rol,
            _ => false,
        };
        if (!permitido)
        {
            throw new Prohibido("este evento no corresponde a quien lo intenta");
        }
        if (evento is EventoTramite.AbrirPago or EventoTramite.AplicarPredial && Tipo != TipoTramite.Predial)
        {
            throw new Conflicto("Solo el predial se paga sin expediente");
        }
        if (evento is (EventoTramite.AprobarSinDocumentos or EventoTramite.AprobarSinDocumentosExento) && Tipo != TipoTramite.NoAdeudo)
        {
            throw new Conflicto("Solo la constancia de no adeudo avanza sin documentos que revisar");
        }
        if (evento == EventoTramite.EmitirAlPagar && Tipo != TipoTramite.NoAdeudo)
        {
            throw new Conflicto("Solo la constancia de no adeudo se emite sin la firma del Director");
        }
        if (evento == EventoTramite.DeOficio && Tipo != TipoTramite.CambioZona)
        {
            throw new Conflicto("Solo el cambio de zona se abre de oficio");
        }
        if (evento is (EventoTramite.AbrirExento or EventoTramite.CancelarExento) && Tipo != TipoTramite.Alta)
        {
            throw new Conflicto("Solo el alta de un bien exento sigue este paso");
        }
        if (evento is (EventoTramite.EnviarTrazo or EventoTramite.DevolverTrazo or EventoTramite.DenegarSinTrazo)
            && Tipo is not (TipoTramite.Alta or TipoTramite.Fusion or TipoTramite.Subdivision))
        {
            throw new Conflicto("Solo el alta, la fusión y la subdivisión llevan trazo");
        }
        // La cédula (BPMN G7) y, desde RF-CAS-04 (#236), la baja y el cambio de propietario que el Director devuelve.
        if (evento is EventoTramite.EnviarAFirma or EventoTramite.DevolverAlGestor or EventoTramite.DevolverAlGestorExento
            && Tipo is not (TipoTramite.Cedula or TipoTramite.Baja or TipoTramite.CambioPropietario))
        {
            throw new Conflicto("Solo la cédula, la baja y el cambio de propietario vuelven con el Gestor antes de autorizarse");
        }
        motivo = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
        if (evento.ExigeMotivo() && motivo is null)
        {
            throw new Validacion("motivo", "El motivo es obligatorio");
        }
        var a = MaquinaTramite.Aplicar(Estado, evento);
        var usuario = actor?.UsuarioId;

        switch (evento)
        {
            case EventoTramite.Firmar:
                var firmante = usuario ?? throw new Prohibido("firma sin actor");
                if (firmante == AtendidoPor || firmante == SolicitanteId)
                {
                    throw new SeparacionFunciones("quien atiende o solicita no autoriza");
                }
                AutorizadoPor = firmante;
                break;
            // De oficio: quien lo abre lo atiende, así no puede también autorizarlo.
            case EventoTramite.DeOficio:
                AtendidoPor = usuario;
                break;
            case EventoTramite.AprobarExpediente or EventoTramite.AprobarExento or EventoTramite.Observar
                or EventoTramite.EnviarAFirma or EventoTramite.AprobarPagado or EventoTramite.RetirarPeticion:
                if (usuario == SolicitanteId)
                {
                    throw new SeparacionFunciones("nadie revisa su propio trámite");
                }
                AtendidoPor = usuario;
                break;
            default:
                break;
        }

        var cambio = new CambioEstado(Estado, a, usuario, motivo);
        Estado = a;
        return cambio;
    }
}

public static class DiasHabiles
{
    public const int PlazoTramite = 15;

    /// <summary>RF-MOV-02: plazo para que el propietario se oponga a un cambio de propietario.</summary>
    public const int PlazoOposicion = 15;

    /// <summary>Suma días hábiles (sin sábados, domingos ni <c>dia_inhabil</c>), RF-TRA-04.</summary>
    public static DateOnly Sumar(DateOnly desde, int dias, IReadOnlySet<DateOnly> inhabiles)
    {
        ArgumentNullException.ThrowIfNull(inhabiles);
        var fecha = desde;
        while (dias > 0)
        {
            fecha = fecha.AddDays(1);
            if (fecha.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !inhabiles.Contains(fecha))
            {
                dias--;
            }
        }
        return fecha;
    }

    /// <summary>#628: horario de atención, en hora de Coatzacoalcos: lunes a viernes hábiles de 8:00 a 15:00.</summary>
    public static bool EnHorario(DateTimeOffset local, IReadOnlySet<DateOnly> inhabiles)
    {
        ArgumentNullException.ThrowIfNull(inhabiles);
        return local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
            && !inhabiles.Contains(DateOnly.FromDateTime(local.DateTime)) && local.Hour is >= 8 and < 15;
    }

    /// <summary>Días naturales que se piden al calendario de una vez.</summary>
    public const int Tramo = 45;

    /// <summary>Más de esto sin un día hábil es un calendario mal capturado, no un plazo.</summary>
    public const int MaximoNaturales = 3 * 366;

    /// <summary>
    /// DIO-7: como <see cref="Sumar"/>, pero pide los días inhábiles al calendario por tramos de <see cref="Tramo"/>
    /// días hasta completar el plazo. Antes se pedía una sola ventana de 45 días naturales y, con un periodo
    /// vacacional largo, los inhábiles que caían después de esa ventana se contaban como hábiles.
    /// </summary>
    /// <param name="inhabilesEntre">Días inhábiles entre dos fechas, ambas incluidas (<c>catalogo.dia_inhabil</c>).</param>
    public static async Task<DateOnly> SumarPorTramos(
        DateOnly desde, int dias, Func<DateOnly, DateOnly, CancellationToken, Task<IReadOnlySet<DateOnly>>> inhabilesEntre, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inhabilesEntre);
        var inhabiles = new HashSet<DateOnly>();
        var consultadoHasta = desde;
        var fecha = desde;
        while (dias > 0)
        {
            fecha = fecha.AddDays(1);
            if (fecha.DayNumber - desde.DayNumber > MaximoNaturales)
            {
                throw new Conflicto("El calendario de días inhábiles no deja días hábiles suficientes para el plazo");
            }
            if (fecha > consultadoHasta)
            {
                consultadoHasta = fecha.AddDays(Tramo - 1);
                inhabiles.UnionWith(await inhabilesEntre(fecha, consultadoHasta, ct));
            }
            if (fecha.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !inhabiles.Contains(fecha))
            {
                dias--;
            }
        }
        return fecha;
    }

    /// <summary>DIO-7: fecha límite contando <paramref name="dias"/> hábiles con el calendario del repositorio.</summary>
    public static Task<DateOnly> Vencimiento(this IRepoTramites repo, DateOnly desde, int dias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(repo);
        return SumarPorTramos(desde, dias, repo.DiasInhabiles, ct);
    }
}

public sealed record NuevoTramite(TipoTramite Tipo, UsuarioId SolicitanteId, PersonaId TitularId, IReadOnlyList<PredioId> Predios, DateOnly FechaLimite);

/// <summary>Predio visible para el actor (RLS) y la persona a cuyo nombre sale el trámite.</summary>
public sealed record PredioParaTramite(PredioId PredioId, PersonaId TitularId);

/// <summary>Documento que pide un trámite (RF-DOC-01), ya filtrado por tipo de persona del titular.</summary>
public sealed record Requisito(string Clave, string Nombre, bool Obligatorio, string? Condicion);

/// <summary>Renglón de «mis trámites» y de la bandeja.</summary>
/// <param name="Devolucion">RF-CAS-04 (#236) y MIG-9 (#308): motivo de la última devolución del Director (cobros, trazo, cédula, constancia o movimiento) mientras el caso no vuelva a él; solo para el personal.</param>
/// <param name="Orden">MIG-11 (#310): la orden de trabajo más reciente del trámite; solo para el personal.</param>
/// <param name="Mio">MIG-11 (#310): el caso lo lleva quien consulta; <c>null</c> para quien no es del personal.</param>
/// <param name="Corregidos">#858: documentos rechazados que el solicitante ya volvió a subir y nadie ha revisado; solo para el personal.</param>
/// <param name="PredioSituacion">#1116: por qué ya no se ve el predio; <c>null</c> si se ve o no tiene predio.</param>
public sealed record ResumenTramite(
    string Folio,
    TipoTramite Tipo,
    EstadoTramite Estado,
    DateTimeOffset FechaSolicitud,
    DateOnly FechaLimite,
    string Titular,
    Guid? PredioUuid,
    string? Clave,
    string? Direccion,
    string? Asignado = null,
    int? DiasHabiles = null,
    string? Devolucion = null,
    OrdenDelTramite? Orden = null,
    bool? Mio = null,
    int? Corregidos = null,
    int? DiasTranscurridos = null,
    int? DocumentoEsperando = null,
    PrioridadCaso? Prioridad = null,
    SituacionPredio? PredioSituacion = null);

/// <summary>
/// #1116: por qué quien pidió el trámite ya no ve su predio. La clave y la dirección salen de lo guardado en el trámite.
/// </summary>
public enum SituacionPredio
{
    /// <summary>Sigue existiendo, pero ya no es suyo ni lo tiene vinculado.</summary>
    Desvinculado,

    /// <summary>Se dio de baja (también al fusionarse o subdividirse).</summary>
    Baja,

    /// <summary>Fue suyo y pasó a otro propietario.</summary>
    Transferido,
}

/// <summary>MIG-11 (#310): la orden de trabajo de un movimiento, para saber su paso real (por trazar, plano por autorizar…).</summary>
/// <param name="Estado"><c>abierta</c>, <c>en_trazo</c>, <c>por_autorizar</c>, <c>devuelta</c>, <c>cerrada</c> o <c>cancelada</c>.</param>
/// <param name="OposicionHasta">Cambio de propietario: último día para oponerse, mientras no venza (#702); antes no se autoriza.</param>
public sealed record OrdenDelTramite(long Id, string Estado, DateOnly? OposicionHasta = null);

/// <summary>Un cambio de estado tal como lo ve el historial.</summary>
/// <param name="Actor">Quién lo hizo (<see cref="ReglasActores.Quien"/>); <c>null</c> si no se consultó.</param>
public sealed record EventoHistorial(EstadoTramite? De, EstadoTramite A, string? Motivo, DateTimeOffset CreadoEn, ActorEvento? Actor = null);

/// <param name="Gestor">Nombre del Gestor del caso; solo para el personal.</param>
/// <param name="Director">Nombre del Director que firmó; solo para el personal.</param>
/// <param name="Cancelacion">Si quien consulta puede cancelarlo; <c>null</c> si no es quien lo solicitó.</param>
/// <param name="Predial">DIO-13: el predial de sus predios, hoy; <c>null</c> si no aplica o quien consulta no puede ver el predio.</param>
public sealed record DetalleTramite(
    ResumenTramite Resumen,
    string? Observaciones,
    IReadOnlyList<EventoHistorial> Eventos,
    IReadOnlyList<Requisito> Requisitos,
    IReadOnlyList<DocumentoExpediente> Documentos,
    string? Gestor = null,
    string? Director = null,
    Cancelacion? Cancelacion = null,
    SituacionPredial? Predial = null,
    bool SinCuenta = false,
    AltaDeclarada? Alta = null,
    bool DeOficio = false);

/// <summary>
/// #774 (RF-MOV-01): lo que declaró quien pidió el alta, para que lo revise después de enviarlo. Lo oficial (trazo,
/// superficie, uso) lo fijan el Gestor y el Director.
/// </summary>
public sealed record AltaDeclarada(
    string? Colonia,
    string? Domicilio,
    string? Calle,
    IReadOnlyList<string> EntreCalles,
    string? TipoPredio,
    string? SuperficieM2,
    string? Terreno,
    bool ConPunto);

/// <summary>DIO-13 (RF-DOC-04): lo que antes probaba el recibo predial y ahora consulta el sistema.</summary>
public enum SituacionPredial
{
    AlCorriente,

    /// <summary>Algún bimestre sin pagar que no ha prescrito (RF-PAG-09).</summary>
    ConAdeudo,
    Exento,
}

/// <summary>Filtro de listados. Quién ve qué lo decide RLS; <c>Abiertos</c> deja fuera los finales.</summary>
/// <param name="Caso">RF-CAS-01: <c>libres</c> o <c>mios</c>; MIG-9 (#308): <c>devueltos</c>, los que el Director devolvió y siguen sin reenviarse; <c>null</c> = todos.</param>
/// <param name="Gestor">MIG-4 (#239): solo los casos que lleva ese usuario.</param>
/// <param name="Persona">MIG-4 (#239): CURP o RFC (ya validados) del titular o de quien lo pidió.</param>
/// <param name="PorPrioridad">#927: la bandeja ordena por prioridad y luego por fecha límite; si no, del más nuevo al más viejo.</param>
public sealed record FiltroTramites(EstadoTramite? Estado, TipoTramite? Tipo, bool Abiertos, Paginacion Paginacion, string? Caso = null, long? Gestor = null, string? Persona = null, bool PorPrioridad = false);

/// <summary>Persistencia de trámites. La implementa la transacción.</summary>
public interface IRepoTramites
{
    /// <summary>Inserta trámite + <c>tramite_predio</c> + primer <c>tramite_evento</c> y encola el aviso. Devuelve id y folio.</summary>
    Task<(TramiteId Id, string Folio)> CrearTramite(NuevoTramite nuevo, CancellationToken ct = default);

    /// <summary><c>SELECT … FOR UPDATE</c> por folio: nadie más lo cambia hasta el commit.</summary>
    Task<Tramite?> TramiteParaActualizar(string folio, CancellationToken ct = default);

    /// <summary>El trámite que RLS deja ver, sin candado: para leer. <c>FOR UPDATE</c> también exige la política de UPDATE, y el Administrador solo lee.</summary>
    Task<TramiteId?> TramiteVisible(string folio, CancellationToken ct = default);

    /// <summary>DIO-5: folio y cuándo entró el trámite a observaciones la última vez; <c>null</c> si nunca entró.</summary>
    Task<(string Folio, DateTimeOffset Desde)?> UltimasObservaciones(TramiteId tramite, CancellationToken ct = default);

    /// <summary>UPDATE con <c>version</c> + INSERT en <c>tramite_evento</c>. <c>false</c> si otro lo cambió antes.</summary>
    Task<bool> GuardarEstadoTramite(Tramite tramite, CambioEstado cambio, CancellationToken ct = default);

    Task GuardarCausaBaja(string folio, string causa, CancellationToken ct = default);

    Task<string?> CausaBaja(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-CAS-01: Gestor que lo lleva.</summary>
    Task<UsuarioId?> CasoAsignado(TramiteId tramite, CancellationToken ct = default);

    /// <summary>Nombre de quien lleva el caso, para decírselo a otro Gestor; <c>null</c> si está libre.</summary>
    Task<string?> NombreAsignado(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-CAS-01: el Gestor toma un caso libre; queda como <c>tomar</c> en el historial del caso.</summary>
    Task AsignarCaso(TramiteId tramite, UsuarioId a, CancellationToken ct = default);

    /// <summary>El solicitante que lo pidió a su nombre queda con la identidad probada; el motivo si no se puede.</summary>
    Task<string?> ConfirmarIdentidad(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-TRA-12: la constancia espera que el solicitante la acepte con su código.</summary>
    Task<bool> FaltaAceptar(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-MOV-10: lo abrió el Gestor (bien exento).</summary>
    Task<bool> EsDeOficio(TramiteId tramite, CancellationToken ct = default);

    Task<IReadOnlySet<DateOnly>> DiasInhabiles(DateOnly desde, DateOnly hasta, CancellationToken ct = default);

    /// <summary>Todos sus predios son exentos (municipal, ejido, institución): no se cobra (RF-PAG-08).</summary>
    Task<bool> TramiteExento(TramiteId tramite, CancellationToken ct = default);

    /// <summary>El trámite ya llegó a «pagado» alguna vez: lo que regresa a corregir no se cobra otra vez.</summary>
    Task<bool> YaPagado(TramiteId tramite, CancellationToken ct = default);

    /// <summary><c>null</c> si el predio no existe o el actor no lo ve (RLS).</summary>
    Task<PredioParaTramite?> PredioParaTramite(Guid uuid, CancellationToken ct = default);

    /// <summary>#1135: por qué el predio no admite trámites (<see cref="Predios.ImpedimentosPredio"/>); <c>null</c> si los admite o no se ve.</summary>
    Task<string?> ImpedimentoPredio(Guid uuid, CancellationToken ct = default);

    /// <summary>Folio de un trámite abierto del mismo tipo sobre el predio.</summary>
    Task<string?> TramiteAbierto(PredioId predio, TipoTramite tipo, CancellationToken ct = default);

    /// <summary>#634: la cuenta actual ve (RLS) todos los predios del trámite, sin dar de baja.</summary>
    Task<bool> VePrediosDelTramite(TramiteId tramite, CancellationToken ct = default);

    /// <summary>#762: el trámite ya no se cobra: sus órdenes pendientes expiran y las por autorizar se cancelan.</summary>
    Task ExpirarOrdenes(TramiteId tramite, CancellationToken ct = default);

    /// <summary>
    /// #633/#637: forma en fila a quienes piden un trámite sobre el mismo predio (candado hasta el fin de la transacción).
    /// Sin él, un doble clic revisaba «¿hay uno abierto?» dos veces antes de que existiera alguno y creaba dos.
    /// </summary>
    Task BloquearPredio(string llave, CancellationToken ct = default);

    /// <summary>RF-TRA-02: el predio tiene algún bimestre con saldo pendiente que aún no prescribe (30 bimestres).</summary>
    Task<bool> TieneAdeudoPredial(PredioId predio, CancellationToken ct = default);

    /// <summary>RF-TRA-02: alguno de los predios del trámite tiene adeudo predial no prescrito (30 bimestres).</summary>
    Task<bool> TramiteTieneAdeudo(TramiteId tramite, CancellationToken ct = default);

    Task<Pagina<ResumenTramite>> ListarTramites(FiltroTramites filtro, CancellationToken ct = default);

    /// <summary><c>null</c> si no existe o el actor no lo ve.</summary>
    Task<DetalleTramite?> DetalleTramite(string folio, CancellationToken ct = default);
}

/// <summary>
/// Lo que la revisión del expediente abre para los movimientos (RF-MOV): la orden de trabajo y el plazo
/// de oposición. En Rust vivía en los repos de órdenes y propiedad; aquí es una interfaz propia para que
/// trámites no dependa del módulo de órdenes. Órdenes la reutiliza, no la duplica.
/// </summary>
public interface IRepoAperturaMovimientos
{
    /// <summary>Abre la OT del trámite con sus predios (origen/resultado). Devuelve el id de la OT.</summary>
    Task<long> AbrirOrdenTrabajo(TramiteId tramite, TipoTramite tipo, UsuarioId abiertaPor, CancellationToken ct = default);

    /// <summary>RF-MOV-02: desde hoy corre el plazo para que el propietario se oponga.</summary>
    Task AbrirOposicion(TramiteId tramite, DateOnly plazo, CancellationToken ct = default);

    /// <summary>EVE-12: a quién se le avisa que puede oponerse, con la clave y el plazo.</summary>
    Task<IReadOnlyList<(Valores.Correo Correo, string Clave, DateOnly Plazo)>> AvisosOposicion(TramiteId tramite, CancellationToken ct = default);

    /// <summary>Por qué un cambio de propietario no puede seguir; <c>null</c> si puede.</summary>
    Task<string?> MotivoNoCambio(TramiteId tramite, CancellationToken ct = default);

    /// <summary>
    /// RF-CAS-04 (#236): la orden del trámite que el Director devolvió al Gestor, si la hay. Mientras exista, aprobar
    /// el expediente no abre otra orden: el Gestor la reenvía.
    /// </summary>
    Task<long?> OrdenDevuelta(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-COB-01: los cobros propuestos esperan la decisión del Director; el expediente ya no se reabre.</summary>
    Task<bool> CobrosConElDirector(TramiteId tramite, CancellationToken ct = default);
}
