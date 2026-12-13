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
    Predial,
}

public static class TramitesExtensiones
{
    /// <summary>Estados que se avisan por correo al solicitante (cuando no los causó él mismo, salvo el acuse).</summary>
    public static bool Avisable(this EstadoTramite e) => e is EstadoTramite.Recibido or EstadoTramite.Observaciones
        or EstadoTramite.PorPagar or EstadoTramite.Emitido or EstadoTramite.Rechazado or EstadoTramite.Vencido
        or EstadoTramite.Cancelado;

    /// <summary>
    /// #770: el aviso de «emitido» dice «ya puedes descargar», así que en estos tipos no sale al cambiar de estado:
    /// lo encola quien crea el archivo (el documento firmado, o el recibo del predial) en cuanto lo guarda.
    /// </summary>
    public static bool AvisaAlTenerArchivo(this TipoTramite t) => t is TipoTramite.Cedula or TipoTramite.NoAdeudo or TipoTramite.Predial;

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

    /// <summary>
    /// #871: movimientos que cambian el predio. Mientras uno está en curso no se pide cédula ni constancia del predio,
    /// y mientras una de esas está en curso no se abre un movimiento.
    /// </summary>
    public static readonly IReadOnlyList<TipoTramite> MovimientosDelPredio =
        [TipoTramite.Fusion, TipoTramite.Subdivision, TipoTramite.Baja, TipoTramite.CambioPropietario];

    /// <summary>El tipo con su artículo, para los mensajes: «una baja», «una cédula catastral».</summary>
    public static string ConArticulo(this TipoTramite t) => t switch
    {
        TipoTramite.Cedula => "una cédula catastral",
        TipoTramite.NoAdeudo => "una constancia de no adeudo",
        TipoTramite.Alta => "un alta",
        TipoTramite.CambioPropietario => "un cambio de propietario",
        TipoTramite.Fusion => "una fusión",
        TipoTramite.Subdivision => "una subdivisión",
        TipoTramite.Baja => "una baja",
        TipoTramite.CambioZona => "un cambio de zona",
        TipoTramite.Predial => "un pago de predial",
        _ => "un trámite",
    };
}
