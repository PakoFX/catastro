using Catastro.Core.Valores;

namespace Catastro.Core.Recibos;

// Recibos del predial por vivienda (RF-40): salen del historial de Tesorería. Los de luz y agua se retiraron
// (RF-RET-01); sus datos siguen en la base como historial.

/// <summary>Estado con el que se muestra un recibo.</summary>
public enum EstadoRecibo
{
    Pendiente,
    Pagado,
    Vencido,
}

/// <summary>Un periodo del predial en <c>padron.v_recibos_predio</c>. <see cref="PeriodoFin"/> es exclusivo.</summary>
public sealed record Recibo(
    string Clave,
    DateOnly PeriodoInicio,
    DateOnly PeriodoFin,
    DateOnly FechaEmision,
    DateOnly FechaLimite,
    Dinero Importe,
    EstadoRecibo Estado,
    DateOnly? PagadoEn);

public static class ReglasRecibos
{
    /// <summary>Un pendiente con la fecha límite pasada se muestra vencido aunque nadie lo haya marcado.</summary>
    public static EstadoRecibo Efectivo(this EstadoRecibo estado, DateOnly fechaLimite, DateOnly hoy) =>
        estado == EstadoRecibo.Pendiente && fechaLimite < hoy ? EstadoRecibo.Vencido : estado;
}

/// <summary>
/// Acceso a datos de recibos. Todo lo que recibe un predio asume que ya pasó por <see cref="PredioDeRecibos"/>,
/// que respeta el RLS de <c>cartografia.predio</c>.
/// </summary>
public interface IRepoRecibosPredial
{
    /// <summary>El predio, si quien está en sesión lo ve.</summary>
    Task<PredioId?> PredioDeRecibos(Guid uuid, CancellationToken ct = default);

    /// <summary>El historial del predial, del más reciente al más viejo, y el total.</summary>
    Task<(IReadOnlyList<Recibo> Recibos, long Total)> RecibosPredial(PredioId predio, Pagina pagina, CancellationToken ct = default);
}
