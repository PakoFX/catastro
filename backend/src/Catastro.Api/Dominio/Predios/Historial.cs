using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Recibos;

namespace Catastro.Api.Dominio.Predios;

// Historial de cada predio: dueños anteriores y movimientos (RF-MOV-12).

/// <summary>Un dueño del predio. El ciudadano ve abreviado a quien no es él y el folio solo de sus trámites.</summary>
/// <param name="Nombre">Completo para el personal y para la persona misma; abreviado («Juan P. L.») para los demás.</param>
/// <param name="Porcentaje">Porción de la propiedad, en por ciento.</param>
/// <param name="Hasta">Día en que dejó de ser dueño; <c>null</c> si lo sigue siendo.</param>
/// <param name="Folio">Trámite que lo hizo dueño; <c>null</c> si vino de la carga del padrón o el ciudadano no lo pidió.</param>
public sealed record DuenoPredio(string Nombre, string Porcentaje, DateOnly Desde, DateOnly? Hasta, string? Folio)
{
    public static DuenoPredio De(DuenoVisible d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new(d.Nombre, Texto.Decimal(d.Porcentaje), d.Desde, d.Hasta, d.Folio);
    }
}

/// <summary>Un movimiento catastral del predio.</summary>
/// <param name="Tipo"><c>alta</c>, <c>cambio_propietario</c>, <c>fusion</c>, <c>subdivision</c>, <c>baja</c> o <c>cambio_zona</c>.</param>
/// <param name="Rol">Papel del predio: <c>objeto</c>, <c>origen</c> (predio que se fusionó o se subdividió) o <c>resultado</c> (predio que salió de él).</param>
/// <param name="ResueltoEn">Cuándo terminó; <c>null</c> si sigue en curso.</param>
/// <param name="Folio">Solo para el personal y en los trámites que pidió el ciudadano.</param>
public sealed record MovimientoPredio(string Tipo, string Estado, string Rol, DateTimeOffset SolicitadoEn, DateTimeOffset? ResueltoEn, string? Folio)
{
    public static MovimientoPredio De(MovimientoVisible m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return new(EnumBd.Texto(m.Tipo), EnumBd.Texto(m.Estado), m.Rol, m.SolicitadoEn, m.ResueltoEn, m.Folio);
    }
}

/// <summary>Historial del predio (RF-MOV-12): dueños del más reciente al más viejo (los vigentes primero) y movimientos del más nuevo al más viejo.</summary>
public sealed record HistorialPredio(DuenoPredio[] Duenos, MovimientoPredio[] Movimientos);

/// <summary>Casos de uso del historial del predio.</summary>
public static class ServicioHistorial
{
    /// <param name="completo">Personal con <c>predio:ver:todos</c>: nombres completos, todos los movimientos y folios.</param>
    public static async Task<HistorialPredio> Consultar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid uuid, bool completo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosPredial, IRepoHistorialPredio
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        // Primero el RLS de cartografia.predio: un predio que no ve es 404. Solo entonces las funciones SECURITY DEFINER.
        var predio = await tx.PredioDeRecibos(uuid, ct) ?? throw new NoEncontrado("predio");
        var duenos = ReglasHistorial.Duenos(await tx.DuenosPredio(predio, ct), completo);
        var movimientos = ReglasHistorial.Movimientos(await tx.MovimientosPredio(predio, ct), completo);
        await tx.Confirmar(ct);
        return new([.. duenos.Select(DuenoPredio.De)], [.. movimientos.Select(MovimientoPredio.De)]);
    }
}
