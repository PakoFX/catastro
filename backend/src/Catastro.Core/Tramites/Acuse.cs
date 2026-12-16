namespace Catastro.Core.Tramites;

// Acuse de recibo de la solicitud (RF-TRA-03): lo que el repositorio entrega para imprimirlo y firmarlo.

/// <summary>Lo que imprime el acuse de una solicitud de cédula o constancia.</summary>
/// <param name="TramiteId">Trámite al que pertenece.</param>
/// <param name="TramiteFolio">Folio del trámite (<c>CAT-AAAA-nnnnnn</c>).</param>
/// <param name="Tipo">Cédula o constancia de no adeudo.</param>
/// <param name="FechaSolicitud">Cuándo se recibió la solicitud.</param>
/// <param name="FechaLimite">Fecha límite de atención (RF-TRA-04).</param>
/// <param name="PredioId">Predio del trámite.</param>
/// <param name="Clave">Clave catastral del predio, si ya tiene.</param>
/// <param name="Direccion">Calle y número del predio.</param>
/// <param name="Colonia">Colonia del predio.</param>
/// <param name="Titular">A nombre de quién está el trámite.</param>
/// <param name="Solicitante">Quién lo pidió.</param>
/// <param name="Identificador">CURP o RFC del solicitante.</param>
public sealed record DatosAcuse(
    TramiteId TramiteId,
    string TramiteFolio,
    TipoTramite Tipo,
    DateTimeOffset FechaSolicitud,
    DateOnly FechaLimite,
    PredioId? PredioId,
    string? Clave,
    string? Direccion,
    string? Colonia,
    string Titular,
    string Solicitante,
    string? Identificador);

/// <summary>El acuse ya emitido de un trámite.</summary>
/// <param name="Folio"><c>ACU-</c> más el folio del trámite.</param>
/// <param name="Uuid">UUID público del QR.</param>
/// <param name="PdfLlave">Llave del PDF en el almacenamiento.</param>
public sealed record AcuseTramite(string Folio, Guid Uuid, string PdfLlave);

/// <summary>#1140: en qué va el acuse de un trámite, para que la pantalla no se quede en «Preparando…» sin saber por qué.</summary>
public enum EstadoAcuse
{
    /// <summary>Ya está el PDF firmado.</summary>
    Listo,

    /// <summary>Su trabajo está en la cola y no ha fallado.</summary>
    Preparando,

    /// <summary>Su trabajo falló (aunque le queden reintentos) o se descartó: el solicitante puede pedir otro.</summary>
    Fallido,

    /// <summary>Nunca se pidió (trámites anteriores al acuse, #864).</summary>
    SinAcuse,
}

/// <summary>El último trabajo <c>emitir_acuse</c> del trámite.</summary>
/// <param name="Terminado">Salió de la cola: hecho o descartado.</param>
/// <param name="ConError">Falló al menos una vez.</param>
public sealed record TrabajoAcuse(bool Terminado, bool ConError);

public static class Acuses
{
    /// <summary>
    /// RF-TRA-03 (#677): toda solicitud que pide alguien lleva acuse de recibo: cédula, constancia, alta, cambio de
    /// propietario, fusión, subdivisión y baja. El cambio de zona y el predial los abre el propio Catastro.
    /// </summary>
    public static bool LlevaAcuse(this TipoTramite tipo) => tipo is TipoTramite.Cedula or TipoTramite.NoAdeudo or TipoTramite.Alta
        or TipoTramite.CambioPropietario or TipoTramite.Fusion or TipoTramite.Subdivision or TipoTramite.Baja;

    /// <summary>Folio del acuse: el del trámite con prefijo <c>ACU-</c> (uno por trámite).</summary>
    public static string Folio(string tramiteFolio) => $"ACU-{tramiteFolio}";

    /// <summary>
    /// #1140: con el acuse, listo. Sin trabajo, nunca se pidió. Un trabajo que falló o que salió de la cola sin dejar
    /// el acuse (descartado) es «fallido»; si no, se está preparando.
    /// </summary>
    public static EstadoAcuse Estado(AcuseTramite? acuse, TrabajoAcuse? trabajo) =>
        acuse is not null ? EstadoAcuse.Listo
        : trabajo is null ? EstadoAcuse.SinAcuse
        : trabajo.Terminado || trabajo.ConError ? EstadoAcuse.Fallido
        : EstadoAcuse.Preparando;

    public static string Texto(this EstadoAcuse e) => e switch
    {
        EstadoAcuse.Listo => "listo",
        EstadoAcuse.Preparando => "preparando",
        EstadoAcuse.Fallido => "fallido",
        _ => "sin_acuse",
    };
}

public interface IRepoAcuses
{
    /// <summary>El acuse del trámite, si ya se emitió.</summary>
    Task<AcuseTramite?> AcuseDelTramite(TramiteId tramite, CancellationToken ct = default);

    /// <summary>#1140: el último trabajo que emite el acuse del trámite; <c>null</c> si nunca se encoló.</summary>
    Task<TrabajoAcuse?> TrabajoAcuse(TramiteId tramite, CancellationToken ct = default);
}
