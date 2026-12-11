namespace Catastro.Core.Tramites;

// DIO-12 (RF-TRA, ERS §8.1): hasta cuándo puede cancelar su trámite quien lo solicitó.

/// <summary>Si el solicitante puede cancelar ahora.</summary>
/// <param name="Puede">El trámite se puede cancelar.</param>
/// <param name="Hasta">Hasta cuándo; <c>null</c> si no hay hora límite («recibido») o ya no se puede.</param>
/// <param name="Motivo">Por qué ya no se puede y qué hacer, mientras el trámite siga abierto (#764); <c>null</c> si se puede o ya terminó.</param>
public sealed record Cancelacion(bool Puede, DateTimeOffset? Hasta = null, string? Motivo = null)
{
    /// <summary>Tiempo para arrepentirse, contado desde que el solicitante lo envió a revisión.</summary>
    public static readonly TimeSpan Plazo = TimeSpan.FromHours(1);

    // El Gestor no cancela por nadie: en ventanilla se pide el rechazo con motivo, que ya es parte de su trabajo (RF-CAS-04).
    private const string QueHacer = "y ya no puedes cancelarlo aquí. Si ya no lo necesitas, acude a la ventanilla de Catastro.";

    /// <summary>
    /// En «recibido», siempre. En «en revisión», solo si viene directo del envío, no ha pasado <see cref="Plazo"/>,
    /// ningún Gestor lo lleva y no hay cobros propuestos. En lo demás, nunca; mientras siga abierto, dice qué hacer (#764).
    /// </summary>
    /// <param name="eventos">Historial, del más viejo al más nuevo: de ahí sale la hora del envío.</param>
    /// <param name="tomado">Un Gestor lleva el caso.</param>
    public static Cancelacion Evaluar(EstadoTramite estado, IReadOnlyList<EventoHistorial> eventos, bool tomado, bool conCobros, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(eventos);
        switch (estado)
        {
            case EstadoTramite.Recibido:
                return new(true);
            case EstadoTramite.Observaciones:
                return new(false, Motivo: $"Tu trámite tiene observaciones {QueHacer}");
            case EstadoTramite.PorPagar:
                return new(false, Motivo: $"Tu trámite ya está aprobado y espera tu pago {QueHacer} Si no pagas, la orden vence sola.");
            case EstadoTramite.Pagado or EstadoTramite.PorAutorizar:
                return new(false, Motivo: "Tu trámite ya se pagó y está en proceso: ya no se puede cancelar.");
            case not EstadoTramite.EnRevision:
                return new(false);
        }
        if (tomado)
        {
            return new(false, Motivo: $"Ya lo está revisando un Gestor {QueHacer}");
        }
        // Lo que volvió a revisión desde otro estado (observaciones, firma) ya lo trabajó alguien, y pudo haberse pagado.
        if (conCobros || eventos is not [.., { De: EstadoTramite.Recibido, A: EstadoTramite.EnRevision } envio])
        {
            return new(false, Motivo: $"Tu trámite ya avanzó en la revisión {QueHacer}");
        }
        var hasta = envio.CreadoEn + Plazo;
        return ahora <= hasta
            ? new(true, hasta)
            : new(false, Motivo: $"Pasó más de una hora desde que lo enviaste {QueHacer}");
    }

    /// <summary>
    /// RF-MOV-10 (#692): el Gestor que abrió el alta de un bien exento la cancela mientras no haya enviado el trazo.
    /// </summary>
    public static Cancelacion EvaluarExento(EstadoTramite estado) => estado switch
    {
        EstadoTramite.Recibido or EstadoTramite.Pagado => new(true),
        EstadoTramite.PorAutorizar => new(false, Motivo: "El trazo ya está con el Director. Para cancelarla, pídele que lo regrese o la rechace."),
        _ => new(false),
    };
}
