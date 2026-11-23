using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Puertos;

namespace Catastro.Api.Dominio.Estadisticas;

/// <summary>Casos de uso de estadísticas (portado de dominio/estadisticas/mod.rs).</summary>
public static class ServicioEstadisticas
{
    /// <summary>Tablero con el filtro: una transacción (RLS) sobre la vista materializada.</summary>
    public static async Task<ReporteServicios> Reporte<TTx>(IAlmacen<TTx> almacen, Contexto ctx, FiltroServicios filtro, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoEstadisticas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var (colonias, calles) = await tx.ServiciosEstadisticas(filtro, ct);
        await tx.Confirmar(ct);
        return ReporteServicios.Nuevo(colonias, calles);
    }

    /// <summary>Celda CSV (RFC 4180): entre comillas si trae coma, comilla o salto.</summary>
    private static string Celda(string t) =>
        t.AsSpan().IndexOfAny(",\"\n") >= 0 ? $"\"{t.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : t;

    private static string Uno(double p) => p.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>CSV de cobertura por colonia con los nueve servicios (RF-EST-03). Sin BOM: lo agrega la ruta.</summary>
    public static string Csv(ReporteServicios r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var s = new StringBuilder("Colonia,Predios");
        foreach (var x in Servicios.Todos)
        {
            s.Append(',').Append(Celda($"{x.Nombre()} (%)"));
        }
        s.Append("\r\n");
        foreach (var c in r.Colonias)
        {
            s.Append(Celda(c.Colonia)).Append(',').Append(c.Cobertura.Predios.ToString(CultureInfo.InvariantCulture));
            foreach (var x in Servicios.Todos)
            {
                s.Append(',').Append(Uno(c.Cobertura.Porcentaje(x)));
            }
            s.Append("\r\n");
        }
        return s.ToString();
    }

    /// <summary>Lo que imprime <c>estadisticas.typ</c>, todo en texto. <paramref name="ahora"/> ya en hora local.</summary>
    public static JsonObject DatosReporte(ReporteServicios r, FiltroServicios filtro, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var e = EstadisticasServicios.De(r);
        var inv = CultureInfo.InvariantCulture;
        return Infra.DatosPdf.Objeto(new
        {
            fecha = ahora.ToString("dd/MM/yyyy HH:mm", inv),
            ejercicio = ahora.ToString("yyyy", inv),
            filtro = $"Zona: {(filtro.Zona is { } z ? EnumBd.Texto(z) : "todas")} · Uso: {(filtro.Uso is { } u ? EnumBd.Texto(u) : "todos")}",
            predios = e.Predios.ToString(inv),
            calles_bajo = e.CallesBajoUmbral.ToString(inv),
            umbral = e.Umbral.ToString(inv),
            total_servicios = e.TotalServicios.ToString(inv),
            servicios = e.Cobertura.Select(c => c.Nombre).ToArray(),
            total = e.Cobertura.Select(c => Uno(c.Porcentaje)).ToArray(),
            colonias = e.Colonias.Select(c => new
            {
                colonia = c.Colonia,
                predios = c.Predios.ToString(inv),
                porcentajes = c.Porcentajes.Select(Uno).ToArray(),
            }).ToArray(),
            calles = e.Calles.Select(c => new
            {
                calle = c.Calle,
                colonia = c.Colonia,
                servicios = c.Servicios.ToString(inv),
            }).ToArray(),
        });
    }
}
