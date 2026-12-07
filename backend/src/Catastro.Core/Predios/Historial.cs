using Catastro.Core.Tramites;

namespace Catastro.Core.Predios;

// Historial de cada predio: dueños anteriores y movimientos (RF-MOV-12). El personal lo ve completo; el
// ciudadano ve el nombre abreviado de los demás dueños, el folio solo de sus trámites y, de los ajenos, solo los
// que ya se emitieron (RF-MOV-11: un cambio en curso no muestra nada hasta que se valida).

/// <summary>Un dueño del predio, vigente o anterior, como sale de <c>padron.duenos_predio</c>.</summary>
/// <param name="Hasta">Día en que dejó de ser dueño; <c>null</c> si lo sigue siendo.</param>
/// <param name="EsQuienConsulta">Es la persona de la sesión.</param>
/// <param name="TramitePropio">El trámite que lo hizo dueño lo pidió quien consulta.</param>
public sealed record DuenoHistorial(
    string? Nombres,
    string? ApellidoPaterno,
    string? ApellidoMaterno,
    string? RazonSocial,
    decimal Porcentaje,
    DateOnly Desde,
    DateOnly? Hasta,
    string? Folio,
    bool EsQuienConsulta,
    bool TramitePropio);

/// <summary>Un movimiento catastral del predio, como sale de <c>padron.movimientos_predio</c>.</summary>
/// <param name="Rol">Papel del predio en el trámite: <c>objeto</c>, <c>origen</c> o <c>resultado</c>.</param>
/// <param name="ResueltoEn">Cuándo terminó; <c>null</c> si sigue en curso.</param>
/// <param name="TramitePropio">Lo pidió quien consulta.</param>
public sealed record MovimientoHistorial(
    TipoTramite Tipo,
    EstadoTramite Estado,
    string Rol,
    DateTimeOffset SolicitadoEn,
    DateTimeOffset? ResueltoEn,
    string Folio,
    bool TramitePropio);

/// <summary>Lo que se muestra de un dueño.</summary>
public sealed record DuenoVisible(string Nombre, decimal Porcentaje, DateOnly Desde, DateOnly? Hasta, string? Folio);

/// <summary>Lo que se muestra de un movimiento.</summary>
public sealed record MovimientoVisible(
    TipoTramite Tipo, EstadoTramite Estado, string Rol, DateTimeOffset SolicitadoEn, DateTimeOffset? ResueltoEn, string? Folio);

public static class ReglasHistorial
{
    /// <summary>
    /// Nombre completo: razón social de una persona moral; si no, nombres y apellidos.
    /// </summary>
    public static string NombreCompleto(DuenoHistorial d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return d.RazonSocial is { Length: > 0 } razon
            ? razon
            : string.Join(' ', new[] { d.Nombres, d.ApellidoPaterno, d.ApellidoMaterno }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
    }

    /// <summary>
    /// Nombre abreviado de una persona física: el primer nombre y la inicial de cada apellido
    /// («Juan Carlos Pérez López» → «Juan P. L.»). La razón social de una persona moral no es dato personal y va completa.
    /// </summary>
    public static string NombreAbreviado(DuenoHistorial d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.RazonSocial is { Length: > 0 } razon)
        {
            return razon;
        }
        var nombre = d.Nombres?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var iniciales = new[] { d.ApellidoPaterno, d.ApellidoMaterno }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => $"{char.ToUpperInvariant(p!.Trim()[0])}.");
        return string.Join(' ', new[] { nombre }.Concat(iniciales).Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <summary>Dueños como los ve quien consulta. <paramref name="completo"/>: personal con <c>predio:ver:todos</c>.</summary>
    public static IReadOnlyList<DuenoVisible> Duenos(IEnumerable<DuenoHistorial> duenos, bool completo)
    {
        ArgumentNullException.ThrowIfNull(duenos);
        return
        [
            .. duenos.Select(d => new DuenoVisible(
                completo || d.EsQuienConsulta ? NombreCompleto(d) : NombreAbreviado(d),
                d.Porcentaje,
                d.Desde,
                d.Hasta,
                completo || d.TramitePropio ? d.Folio : null)),
        ];
    }

    /// <summary>
    /// Movimientos como los ve quien consulta. El ciudadano ve los suyos con folio y, de los ajenos, solo los emitidos
    /// y sin folio.
    /// </summary>
    public static IReadOnlyList<MovimientoVisible> Movimientos(IEnumerable<MovimientoHistorial> movimientos, bool completo)
    {
        ArgumentNullException.ThrowIfNull(movimientos);
        return
        [
            .. movimientos
                .Where(m => completo || m.TramitePropio || m.Estado == EstadoTramite.Emitido)
                .Select(m => new MovimientoVisible(
                    m.Tipo, m.Estado, m.Rol, m.SolicitadoEn, m.ResueltoEn, completo || m.TramitePropio ? m.Folio : null)),
        ];
    }
}

/// <summary>Lectura del historial (<c>padron.duenos_predio</c> y <c>padron.movimientos_predio</c>).</summary>
public interface IRepoHistorialPredio
{
    /// <summary>Solo con un predio que quien está en sesión ya vio por RLS.</summary>
    Task<IReadOnlyList<DuenoHistorial>> DuenosPredio(PredioId predio, CancellationToken ct = default);

    /// <summary>Solo con un predio que quien está en sesión ya vio por RLS.</summary>
    Task<IReadOnlyList<MovimientoHistorial>> MovimientosPredio(PredioId predio, CancellationToken ct = default);
}
