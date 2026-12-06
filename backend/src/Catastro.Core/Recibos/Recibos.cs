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

    /// <summary>Sin pagar y fuera de los últimos 30 bimestres: ya no se cobra (RF-PAG-09).</summary>
    Prescrito,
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
    /// <summary>Bimestres que se cobran, contando el de hoy: 5 años.</summary>
    public const int BimestresCobrables = 30;

    /// <summary>
    /// RF-PAG-09: del predial sin pagar solo se cobran los últimos 30 bimestres contando el actual, de hoy hacia atrás;
    /// lo más viejo prescribe. La misma regla que <c>padron.predial_prescrito</c> (0048).
    /// </summary>
    public static bool Prescrito(int ejercicio, int periodo, DateOnly hoy) =>
        (hoy.Year * 6) + ((hoy.Month - 1) / 2) - ((ejercicio * 6) + periodo - 1) >= BimestresCobrables;

    /// <summary>Lo pendiente que ya prescribió se muestra prescrito; si no, con la fecha límite pasada, vencido.</summary>
    public static EstadoRecibo Efectivo(this EstadoRecibo estado, DateOnly periodoInicio, DateOnly fechaLimite, DateOnly hoy) =>
        estado != EstadoRecibo.Pendiente ? estado
        : Prescrito(periodoInicio.Year, ((periodoInicio.Month - 1) / 2) + 1, hoy) ? EstadoRecibo.Prescrito
        : fechaLimite < hoy ? EstadoRecibo.Vencido
        : estado;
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
