namespace Catastro.Core.Tramites;

/// <summary>Estados del trámite (<c>catalogo.estado_tramite</c>). Etiquetas en snake_case como en la BD.</summary>
public enum EstadoTramite
{
    Recibido,
    EnRevision,
    Observaciones,
    PorPagar,
    Pagado,
    PorAutorizar,
    Emitido,
    Rechazado,
    Vencido,
    Cancelado,
}

/// <summary>Tipos de trámite (<c>catalogo.tipo_tramite</c>).</summary>
public enum TipoTramite
{
    Cedula,
    NoAdeudo,
    Alta,
    CambioPropietario,
    Fusion,
    Subdivision,
    Baja,
    CambioZona,
}

public static class TramitesExtensiones
{
    /// <summary>ERS §14.1: el alta la resuelve el Autorizador; lo demás, el Director.</summary>
    public static Rol QuienAutoriza(this TipoTramite t) => t == TipoTramite.Alta ? Rol.Autorizador : Rol.Director;

    /// <summary>Estados que se avisan por correo al solicitante (cuando no los causó él mismo, salvo el acuse).</summary>
    public static bool Avisable(this EstadoTramite e) => e is EstadoTramite.Recibido or EstadoTramite.Observaciones
        or EstadoTramite.PorPagar or EstadoTramite.Emitido or EstadoTramite.Rechazado or EstadoTramite.Vencido
        or EstadoTramite.Cancelado;

    public static bool EsFinal(this EstadoTramite e) =>
        e is EstadoTramite.Emitido or EstadoTramite.Rechazado or EstadoTramite.Vencido or EstadoTramite.Cancelado;

    public static string Texto(this EstadoTramite e) => EnumBd.Texto(e);

    public static string Texto(this TipoTramite t) => EnumBd.Texto(t);

    /// <summary>Días de vigencia del documento emitido (RF-TRA-08). <c>null</c> = no vence.</summary>
    public static int? VigenciaDias(this TipoTramite t) => t switch
    {
        TipoTramite.Cedula => 90,
        TipoTramite.NoAdeudo => 60,
        _ => null,
    };

    /// <summary>RF-TRA-01/02: lo que el ciudadano o la notaría piden en línea; lo demás es de ventanilla.</summary>
    public static bool SeSolicitaEnLinea(this TipoTramite t) => t is TipoTramite.Cedula or TipoTramite.NoAdeudo;
}
