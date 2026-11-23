namespace Catastro.Core.Tramites;

// Solo el enum, porque lo usa la cola de trabajos (AvisarTramite). La máquina de estados
// completa del trámite (crates/core/src/tramites.rs) se porta con el módulo de trámites.

/// <summary>Estados del trámite (<c>tramites.estado_tramite</c>). Etiquetas en snake_case como en la BD.</summary>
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
