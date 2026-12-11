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

    public static async Task<EstadisticasAdeudo> Adeudo<TTx>(IAlmacen<TTx> almacen, Contexto ctx, FiltroServicios filtro, CancellationToken ct)
        where TTx : ITransaccion, IRepoEstadisticas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var colonias = await tx.AdeudoEstadisticas(filtro, ct);
        await tx.Confirmar(ct);
        return EstadisticasAdeudo.De(colonias);
    }

    public static async Task<EstadisticasContribuyentesPredial> ContribuyentesPredial<TTx>(
        IAlmacen<TTx> almacen, Contexto ctx, GrupoAdeudoPredial? grupo, Pagina? pagina, DateOnly hoy, CancellationToken ct)
        where TTx : ITransaccion, IRepoEstadisticas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var reporte = await tx.ContribuyentesPredialEstadisticas(grupo, pagina, hoy, ct);
        await tx.Confirmar(ct);
        return EstadisticasContribuyentesPredial.De(reporte);
    }

    public static async Task<EstadisticasRecaudacion> Recaudacion<TTx>(IAlmacen<TTx> almacen, Contexto ctx, PeriodoRecaudacion periodo, CancellationToken ct)
        where TTx : ITransaccion, IRepoEstadisticas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var filas = await tx.RecaudacionEstadisticas(periodo, ct);
        await tx.Confirmar(ct);
        return EstadisticasRecaudacion.De(periodo, filas);
    }

    public static async Task<EstadisticasTramites> Tramites<TTx>(IAlmacen<TTx> almacen, Contexto ctx, PeriodoTramites periodo, CancellationToken ct)
        where TTx : ITransaccion, IRepoEstadisticas
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var reporte = await tx.TramitesEstadisticas(periodo, ct);
        await tx.Confirmar(ct);
        return EstadisticasTramites.De(reporte);
    }

    /// <summary>Celda CSV (RFC 4180): entre comillas si trae coma, comilla o salto.</summary>
    private static string Celda(string t) =>
        t.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{t.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : t;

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

    public static string Csv(EstadisticasAdeudo r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var s = new StringBuilder("Colonia ID,Colonia,Predios con adeudo,Predios totales,Monto adeudado\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var c in r.Colonias)
        {
            s.Append(inv, $"{c.ColoniaId},{Celda(c.Colonia)},{c.PrediosConAdeudo},{c.PrediosTotales},{c.MontoAdeudado.ComoTexto()}\r\n");
        }
        s.Append(inv, $",Total,{r.PrediosConAdeudo},{r.PrediosTotales},{r.MontoAdeudado.ComoTexto()}\r\n");
        return s.ToString();
    }

    public static string Csv(EstadisticasContribuyentesPredial r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var s = new StringBuilder("Contribuyente,Colonia,Grupo,Predios,Bimestres con adeudo,Antigüedad (bimestres),Monto adeudado\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var e in r.Elementos)
        {
            s.Append(inv, $"{Celda(e.Nombre)},{Celda(e.Colonia)},{Celda(e.EtiquetaGrupo)},{e.Predios},{e.BimestresAdeudo},{e.AntiguedadBimestres},{e.MontoAdeudado.ComoTexto()}\r\n");
        }
        var totalPredios = r.Elementos.Sum(e => e.Predios);
        var totalMonto = Catastro.Core.Valores.Dinero.Sumar(r.Elementos.Select(e => e.MontoAdeudado));
        s.Append(inv, $"Total,,{r.Total} contribuyentes,{totalPredios},,,{totalMonto.ComoTexto()}\r\n");
        return s.ToString();
    }

    public static string Csv(EstadisticasRecaudacion r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var s = new StringBuilder("Mes,Método,Pagos,Monto\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var mes in r.Meses)
        {
            foreach (var metodo in mes.Metodos)
            {
                s.Append(inv, $"{mes.Mes},{Celda(Metodo(metodo.Metodo))},{metodo.Pagos},{metodo.Monto.ComoTexto()}\r\n");
            }
        }
        s.Append(inv, $"Total,,{r.TotalPagos},{r.MontoTotal.ComoTexto()}\r\n");
        return s.ToString();
    }

    public static string Csv(EstadisticasTramites r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var s = new StringBuilder("Tipo,Estado,Trámites,Terminados con tiempo,Mediana (días),Promedio (días)\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var f in r.Desglose)
        {
            // Lo mismo que el PDF: «Alta de predio», «Por autorizar», no los códigos de la base.
            s.Append(inv, $"{Celda(Etiqueta(f.Tipo))},{Celda(Etiqueta(f.Estado))},{f.Tramites},,,\r\n");
        }
        s.Append(inv, $"Total,,{r.TotalTramites},{r.TerminadosConTiempo},{r.MedianaDias:0.00},{r.PromedioDias:0.00}\r\n");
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
            filtro = TextoFiltro(filtro),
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

    public static JsonObject DatosReporte(EstadisticasAdeudo r, FiltroServicios filtro, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(filtro);
        var inv = CultureInfo.InvariantCulture;
        return DatosReporteTabular("Adeudo predial por colonia", TextoFiltro(filtro), ahora,
            ["Colonia", "Predios con adeudo", "Predios totales", "Monto adeudado"],
            r.Colonias.Select(c => new[]
            {
                c.Colonia, c.PrediosConAdeudo.ToString(inv), c.PrediosTotales.ToString(inv), Monto(c.MontoAdeudado.ComoTexto()),
            }),
            ["Total", r.PrediosConAdeudo.ToString(inv), r.PrediosTotales.ToString(inv), Monto(r.MontoAdeudado.ComoTexto())],
            [["Monto adeudado", Monto(r.MontoAdeudado.ComoTexto())], ["Predios con adeudo", r.PrediosConAdeudo.ToString(inv)]]);
    }

    public static JsonObject DatosReporte(EstadisticasContribuyentesPredial r, GrupoAdeudoPredial? grupo, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(r);
        var inv = CultureInfo.InvariantCulture;
        var subtitulo = grupo is { } g
            ? $"Grupo: {g.Etiqueta()} · Prescripción: últimos 30 bimestres (RF-PAG-09)"
            : "Todos los grupos · Prescripción: últimos 30 bimestres (RF-PAG-09)";
        var totalPredios = r.Elementos.Sum(e => e.Predios);
        var totalMonto = Catastro.Core.Valores.Dinero.Sumar(r.Elementos.Select(e => e.MontoAdeudado));
        return DatosReporteTabular("Contribuyentes por estado del predial", subtitulo, ahora,
            ["Contribuyente", "Colonia", "Grupo", "Predios", "Bimestres", "Monto adeudado"],
            r.Elementos.Take(500).Select(e => new[]
            {
                e.Nombre, e.Colonia, e.EtiquetaGrupo, e.Predios.ToString(inv),
                e.BimestresAdeudo.ToString(inv), Monto(e.MontoAdeudado.ComoTexto()),
            }),
            ["Total", "", $"{r.Total.ToString(inv)} contribuyentes", totalPredios.ToString(inv), "", Monto(totalMonto.ComoTexto())],
            [
                ["Contribuyentes", r.Total.ToString(inv)],
                ["Predios", totalPredios.ToString(inv)],
                ["Monto adeudado", Monto(totalMonto.ComoTexto())],
            ]);
    }

    public static JsonObject DatosReporte(EstadisticasRecaudacion r, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(r);
        var inv = CultureInfo.InvariantCulture;
        return DatosReporteTabular("Recaudación mensual", $"Periodo: {r.Desde} a {r.Hasta}", ahora,
            ["Mes", "Método", "Pagos", "Monto"],
            r.Meses.SelectMany(m => m.Metodos.Select(p => new[]
            {
                m.Mes, Metodo(p.Metodo),
                p.Pagos.ToString(inv), Monto(p.Monto.ComoTexto()),
            }).Append([m.Mes, "Subtotal", m.Pagos.ToString(inv), Monto(m.Monto.ComoTexto())])),
            ["Total", "", r.TotalPagos.ToString(inv), Monto(r.MontoTotal.ComoTexto())],
            [["Monto recaudado", Monto(r.MontoTotal.ComoTexto())], ["Pagos confirmados", r.TotalPagos.ToString(inv)]]);
    }

    public static JsonObject DatosReporte(EstadisticasTramites r, PeriodoTramites periodo, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(periodo);
        var inv = CultureInfo.InvariantCulture;
        var desde = periodo.Desde?.ToString("dd/MM/yyyy", inv) ?? "sin inicio";
        var hasta = periodo.Hasta?.ToString("dd/MM/yyyy", inv) ?? "sin fin";
        return DatosReporteTabular("Trámites y tiempos de atención", $"Periodo: {desde} a {hasta}", ahora,
            ["Tipo", "Estado", "Trámites"],
            r.Desglose.Select(f => new[] { Etiqueta(f.Tipo), Etiqueta(f.Estado), f.Tramites.ToString(inv) }),
            ["Total", "", r.TotalTramites.ToString(inv)],
            [
                ["Terminados con tiempo", r.TerminadosConTiempo.ToString(inv)],
                ["Mediana (días)", r.MedianaDias?.ToString("0.00", inv) ?? "Sin datos"],
                ["Promedio (días)", r.PromedioDias?.ToString("0.00", inv) ?? "Sin datos"],
            ]);
    }

    private static string Metodo(string metodo) => metodo switch
    {
        "card" => "Tarjeta",
        "bank_account" => "Transferencia SPEI",
        "store" => "Pago en tienda",
        _ => metodo,
    };

    private static string Etiqueta(string clave) => clave switch
    {
        "cedula" => "Cédula catastral",
        "no_adeudo" => "Constancia de no adeudo",
        "alta" => "Alta de predio",
        "fusion" => "Fusión",
        "subdivision" => "Subdivisión",
        "predial" => "Pago de predial",
        "en_revision" => "En revisión",
        "cambio_propietario" => "Cambio de propietario",
        "cambio_zona" => "Cambio de zona",
        _ => string.Concat(clave[..1].ToUpperInvariant(), clave.AsSpan(1)).Replace('_', ' '),
    };

    private static string TextoFiltro(FiltroServicios filtro) =>
        $"Zona: {(filtro.Zona is { } z ? EnumBd.Texto(z) : "todas")} · Uso: {(filtro.Uso is { } u ? EnumBd.Texto(u) : "todos")}";

    private static string Monto(string monto) => $"${monto} MXN";

    private static JsonObject DatosReporteTabular(string titulo, string subtitulo, DateTimeOffset ahora,
        string[] columnas, IEnumerable<string[]> filas, string[] total, string[][] indicadores) => Infra.DatosPdf.Objeto(new
        {
            titulo,
            subtitulo,
            fecha = ahora.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            ejercicio = ahora.ToString("yyyy", CultureInfo.InvariantCulture),
            columnas,
            filas = filas.ToArray(),
            total,
            indicadores,
        });
}
