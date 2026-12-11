using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Pagos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoEstadisticas</c>: agrega <c>cartografia.mv_servicios_predio</c> con el filtro de zona y uso
/// (portado de infra/postgres/estadisticas.rs).
/// </summary>
public sealed partial class PgTx : IRepoEstadisticas
{
    private const string FiltroEstadisticas =
        "(@zona::text IS NULL OR tipo_zona::text = @zona) AND (@uso::text IS NULL OR uso::text = @uso)";

    // Con propiedades y no constructor: Dapper no empata `long?` ni `bigint[]` con los parámetros de un record.
    private sealed class FilaEstadisticasColonia
    {
        public long? ColoniaId { get; init; }
        public string Colonia { get; init; } = "";
        public long Predios { get; init; }
        public long[] Con { get; init; } = [];
    }

    private sealed record FilaEstadisticasCalle(string Calle, string Colonia, long Predios, long Servicios);

    private sealed class FilaEstadisticasAdeudo
    {
        public long? ColoniaId { get; init; }
        public string Colonia { get; init; } = "";
        public long PrediosConAdeudo { get; init; }
        public long PrediosTotales { get; init; }
        public decimal MontoAdeudado { get; init; }
    }

    private sealed record FilaEstadisticasRecaudacion(DateOnly Mes, string Metodo, long Pagos, decimal Monto);

    private sealed class FilaEstadisticasTramites
    {
        public string? Tipo { get; init; }
        public string? Estado { get; init; }
        public long Tramites { get; init; }
        public long TerminadosConTiempo { get; init; }
        public decimal? MedianaDias { get; init; }
        public decimal? PromedioDias { get; init; }
    }

    private sealed class FilaGrupoPredial
    {
        public string Grupo { get; init; } = "";
        public long Contribuyentes { get; init; }
        public long Predios { get; init; }
        public decimal MontoAdeudado { get; init; }
    }

    private sealed class FilaColoniaGrupoPredial
    {
        public long? ColoniaId { get; init; }
        public string Colonia { get; init; } = "";
        public long Contribuyentes { get; init; }
        public long Predios { get; init; }
        public decimal MontoAdeudado { get; init; }
    }

    private sealed class FilaContribuyentePredial
    {
        public string Nombre { get; init; } = "";
        public string Colonia { get; init; } = "";
        public long Predios { get; init; }
        public int BimestresAdeudo { get; init; }
        public int AntiguedadBimestres { get; init; }
        public string Grupo { get; init; } = "";
        public decimal MontoAdeudado { get; init; }
        public long Total { get; init; }
    }

    /// <summary>
    /// #698: los predios activos con su titular y su adeudo, una vez por petición: las tres consultas del reporte leen de
    /// esta tabla temporal (se borra al terminar la transacción) en vez de repetir el cálculo.
    /// </summary>
    private const string TablaPrediosTitular = """
        DROP TABLE IF EXISTS est_predios_titular;
        CREATE TEMP TABLE est_predios_titular ON COMMIT DROP AS
        WITH adeudo_predio AS (
            SELECT h.predio_id,
                   coalesce(sum(h.saldo), 0) AS saldo,
                   count(*)::int AS bimestres,
                   min(h.ejercicio * 6 + h.periodo - 1) AS min_bimestre
              FROM padron.historial_predial h
             WHERE h.saldo > 0
               AND NOT padron.predial_prescrito(h.ejercicio, h.periodo, @hoy)
             GROUP BY h.predio_id
        ),
        -- #698: el titular de cada predio (el de mayor porcentaje) en una pasada. Un LATERAL … LIMIT 1 por predio tomaba el
        -- índice de exclusión (persona_id primero) y pasaba de 60 s con los 184 mil predios de Datagen.
        titular AS (
            SELECT DISTINCT ON (pp.predio_id) pp.predio_id, pp.persona_id
              FROM padron.propietario_predio pp
             WHERE upper_inf(pp.vigencia)
             ORDER BY pp.predio_id, pp.porcentaje DESC, pp.vinculo_id
        ),
        predios_titular AS (
            SELECT p.predio_id,
                   ti.persona_id,
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS nombre,
                   p.colonia_id,
                   coalesce(c.nombre, 'Sin colonia') AS colonia,
                   CASE WHEN p.exento THEN 0::numeric ELSE coalesce(a.saldo, 0) END AS saldo_predio,
                   CASE WHEN p.exento THEN 0 ELSE coalesce(a.bimestres, 0) END AS bimestres_adeudo,
                   CASE WHEN p.exento OR a.min_bimestre IS NULL THEN 0
                        ELSE greatest(@bimestreActual - a.min_bimestre + 1, 1) END AS antiguedad_bimestres
              FROM cartografia.predio p
              JOIN titular ti ON ti.predio_id = p.predio_id
              JOIN padron.persona pe ON pe.persona_id = ti.persona_id
              LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
              LEFT JOIN adeudo_predio a ON a.predio_id = p.predio_id
             WHERE p.estado = 'activo'
        )
        SELECT * FROM predios_titular
        """;

    private const string CteContribuyentesPredial = """
        WITH contribuyentes_base AS (
            SELECT persona_id,
                   nombre,
                   (array_agg(colonia ORDER BY saldo_predio DESC, predio_id))[1] AS colonia,
                   count(*) AS predios,
                   sum(bimestres_adeudo)::int AS bimestres_adeudo,
                   max(antiguedad_bimestres)::int AS antiguedad_bimestres,
                   coalesce(sum(saldo_predio), 0) AS monto_adeudado
              FROM est_predios_titular
             GROUP BY persona_id, nombre
        ),
        contribuyentes AS (
            SELECT persona_id,
                   nombre,
                   colonia,
                   predios,
                   bimestres_adeudo,
                   antiguedad_bimestres,
                   monto_adeudado,
                   CASE
                       WHEN antiguedad_bimestres <= 0 THEN 'al_corriente'
                       WHEN antiguedad_bimestres < 6 THEN 'vencidos'
                       WHEN antiguedad_bimestres < 12 THEN 'un_anio'
                       WHEN antiguedad_bimestres < 30 THEN 'dos_anios'
                       ELSE 'cinco_anios'
                   END AS grupo
              FROM contribuyentes_base
        )
        """;

    public async Task<(IReadOnlyList<CoberturaColonia> Colonias, IReadOnlyList<CalleServicios> Calles)> ServiciosEstadisticas(
        FiltroServicios filtro, CancellationToken ct = default)
    {
        var args = ArgumentosFiltroEstadisticas(filtro);
        // Una columna por servicio, en el orden de Servicios.Todos. Las etiquetas salen del enum (no del cliente).
        var columnas = string.Join(", ", Servicios.Todos.Select(s =>
            $"count(*) FILTER (WHERE '{EnumBd.Texto(s)}' = ANY (servicios::text[]))"));
        var colonias = await Conexion.QueryAsync<FilaEstadisticasColonia>(Cmd(
            $"""
            SELECT colonia_id, coalesce(colonia, 'Sin colonia') AS colonia, count(*) AS predios, ARRAY[{columnas}]::bigint[] AS con
              FROM cartografia.mv_servicios_predio WHERE {FiltroEstadisticas} GROUP BY 1, 2
            """,
            args,
            ct));
        // Servicios de una calle (por colonia): los que tiene la mayoría de sus predios.
        var calles = await Conexion.QueryAsync<FilaEstadisticasCalle>(Cmd(
            $"""
            WITH f AS (SELECT * FROM cartografia.mv_servicios_predio WHERE {FiltroEstadisticas}),
                 g AS (SELECT calle_id, calle, coalesce(colonia, 'Sin colonia') AS colonia, count(*) AS predios
                         FROM f GROUP BY 1, 2, 3),
                 s AS (SELECT calle_id, coalesce(colonia, 'Sin colonia') AS colonia, x, count(*) AS n
                         FROM f, unnest(servicios) x GROUP BY 1, 2, 3)
            SELECT g.calle, g.colonia, g.predios, count(s.x) FILTER (WHERE 2 * s.n > g.predios) AS servicios
              FROM g LEFT JOIN s USING (calle_id, colonia)
             GROUP BY g.calle_id, g.calle, g.colonia, g.predios
            """,
            args,
            ct));
        return (
            [.. colonias.Select(c => new CoberturaColonia(c.ColoniaId, c.Colonia, new Cobertura(c.Predios, c.Con)))],
            [.. calles.Select(c => new CalleServicios(c.Calle, c.Colonia, c.Predios, c.Servicios))]);
    }

    public async Task<IReadOnlyList<AdeudoColonia>> AdeudoEstadisticas(FiltroServicios filtro, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaEstadisticasAdeudo>(Cmd(
            $"""
            WITH predios AS (
                SELECT p.colonia_id, coalesce(c.nombre, 'Sin colonia') AS colonia, p.uso,
                       coalesce(p.tipo_zona, r.tipo_zona) AS tipo_zona,
                       greatest(a.saldo_total, 0) AS saldo
                  FROM cartografia.predio p
                  LEFT JOIN cartografia.colonia c USING (colonia_id)
                  LEFT JOIN cartografia.manzana m ON m.manzana_id = p.manzana_id
                  LEFT JOIN cartografia.region r ON r.region_id = m.region_id
                  LEFT JOIN padron.mv_adeudo_predio a USING (predio_id)
                 -- Como «Predios activos»: un predio en trámite o dado de baja no cuenta para el adeudo.
                 WHERE p.estado = 'activo'
            )
            SELECT colonia_id, colonia, count(*) FILTER (WHERE saldo > 0) AS predios_con_adeudo,
                   count(*) AS predios_totales, sum(saldo) AS monto_adeudado
              FROM predios WHERE {FiltroEstadisticas}
             GROUP BY colonia_id, colonia ORDER BY colonia, colonia_id
            """,
            ArgumentosFiltroEstadisticas(filtro), ct));
        return [.. filas.Select(f => new AdeudoColonia(f.ColoniaId, f.Colonia, f.PrediosConAdeudo, f.PrediosTotales, Dinero.Nuevo(f.MontoAdeudado)))];
    }

    public async Task<ReporteContribuyentesPredial> ContribuyentesPredialEstadisticas(
        GrupoAdeudoPredial? grupo, Pagina? pagina, DateOnly hoy, CancellationToken ct = default)
    {
        var bimestreActual = hoy.Year * 6 + (hoy.Month - 1) / 2;
        var grupoTexto = grupo is { } g ? EnumBd.Texto(g) : null;
        var args = new
        {
            hoy,
            bimestreActual,
            grupo = grupoTexto,
            limite = pagina?.Limite,
            desplazamiento = pagina?.Desplazamiento,
        };

        await Conexion.ExecuteAsync(Cmd(TablaPrediosTitular, args, ct));
        var resumenFilas = (await Conexion.QueryAsync<FilaGrupoPredial>(Cmd(
            $"""
            {CteContribuyentesPredial}
            SELECT grupo, count(*) AS contribuyentes, coalesce(sum(predios), 0) AS predios,
                   coalesce(sum(monto_adeudado), 0) AS monto_adeudado
              FROM contribuyentes
             GROUP BY grupo
            """, args, ct))).ToDictionary(f => EnumBd.Parse<GrupoAdeudoPredial>(f.Grupo));

        var grupos = GruposAdeudoPredial.Todos.Select(k => resumenFilas.TryGetValue(k, out var f)
            ? new ResumenGrupoPredial(k, f.Contribuyentes, f.Predios, Dinero.Nuevo(f.MontoAdeudado))
            : new ResumenGrupoPredial(k, 0, 0, Dinero.Cero)).ToList();

        var colonias = (await Conexion.QueryAsync<FilaColoniaGrupoPredial>(Cmd(
            $"""
            {CteContribuyentesPredial}
            SELECT p.colonia_id, p.colonia, count(DISTINCT p.persona_id) AS contribuyentes,
                   count(*) AS predios, coalesce(sum(p.saldo_predio), 0) AS monto_adeudado
              FROM est_predios_titular p
              JOIN contribuyentes c USING (persona_id)
             WHERE (@grupo::text IS NULL OR c.grupo = @grupo)
             GROUP BY p.colonia_id, p.colonia
             ORDER BY monto_adeudado DESC, contribuyentes DESC, p.colonia, p.colonia_id
            """, args, ct))).Select(c => new ColoniaGrupoPredial(
            c.ColoniaId, c.Colonia, c.Contribuyentes, c.Predios, Dinero.Nuevo(c.MontoAdeudado))).ToList();

        var paginacionSql = pagina is null ? "" : " LIMIT @limite OFFSET @desplazamiento";
        var filas = (await Conexion.QueryAsync<FilaContribuyentePredial>(Cmd(
            $"""
            {CteContribuyentesPredial}
            SELECT nombre, colonia, predios, bimestres_adeudo, antiguedad_bimestres, grupo, monto_adeudado,
                   count(*) OVER () AS total
              FROM contribuyentes
             WHERE (@grupo::text IS NULL OR grupo = @grupo)
             ORDER BY monto_adeudado DESC, antiguedad_bimestres DESC, nombre ASC{paginacionSql}
            """, args, ct))).AsList();

        var total = filas.Count > 0 ? filas[0].Total : 0;
        var elementos = filas.Select(f => new ContribuyenteAdeudoPredial(
            f.Nombre, f.Colonia, f.Predios, f.BimestresAdeudo, f.AntiguedadBimestres,
            EnumBd.Parse<GrupoAdeudoPredial>(f.Grupo), Dinero.Nuevo(f.MontoAdeudado))).ToList();

        return new(grupo, grupos, colonias, elementos, total);
    }

    public async Task<IReadOnlyList<RecaudacionMesMetodo>> RecaudacionEstadisticas(PeriodoRecaudacion periodo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(periodo);
        var filas = await Conexion.QueryAsync<FilaEstadisticasRecaudacion>(Cmd(
            """
            SELECT date_trunc('month', completado_en AT TIME ZONE 'America/Mexico_City')::date AS mes,
                   metodo::text AS metodo, count(*) AS pagos, sum(monto) AS monto
              FROM pagos.pago
             WHERE estado = 'completed'
               AND completado_en >= (@desde::date::timestamp AT TIME ZONE 'America/Mexico_City')
               AND completado_en < ((@hasta::date + interval '1 month') AT TIME ZONE 'America/Mexico_City')
             GROUP BY 1, 2 ORDER BY 1, 2
            """,
            new { periodo.Desde, periodo.Hasta }, ct));
        return [.. filas.Select(f => new RecaudacionMesMetodo(f.Mes, EnumBd.Parse<MetodoPago>(f.Metodo), f.Pagos, Dinero.Nuevo(f.Monto)))];
    }

    public async Task<ReporteTramites> TramitesEstadisticas(PeriodoTramites periodo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(periodo);
        // #653: los cancelados terminan sin que nadie los atienda; con ellos la mediana salía en 0 días.
        var finales = Enum.GetValues<EstadoTramite>()
            .Where(e => e.EsFinal() && e != EstadoTramite.Cancelado).Select(e => e.Texto()).ToArray();
        var filas = (await Conexion.QueryAsync<FilaEstadisticasTramites>(Cmd(
            """
            WITH filtrados AS (
                SELECT tramite_id, tipo, estado, fecha_solicitud
                  FROM tramites.tramite
                 WHERE (@desde::date IS NULL OR fecha_solicitud >= (@desde::date::timestamp AT TIME ZONE 'America/Mexico_City'))
                   AND (@hasta::date IS NULL OR fecha_solicitud < ((@hasta::date + 1)::timestamp AT TIME ZONE 'America/Mexico_City'))
            ), cierres AS (
                SELECT e.tramite_id, max(e.creado_en) AS cerrado_en
                  FROM tramites.tramite_evento e JOIN filtrados t USING (tramite_id)
                 WHERE e.a_estado = t.estado AND e.a_estado::text = ANY (@finales) AND e.creado_en >= t.fecha_solicitud
                 GROUP BY e.tramite_id
            ), duraciones AS (
                SELECT t.tipo, t.estado, extract(epoch FROM (c.cerrado_en - t.fecha_solicitud)) / 86400 AS dias
                  FROM filtrados t LEFT JOIN cierres c USING (tramite_id)
            )
            SELECT tipo::text AS tipo, estado::text AS estado, count(*) AS tramites,
                   count(dias) AS terminados_con_tiempo,
                   round((percentile_cont(0.5) WITHIN GROUP (ORDER BY dias))::numeric, 2) AS mediana_dias,
                   round(avg(dias), 2) AS promedio_dias
              FROM duraciones GROUP BY GROUPING SETS ((tipo, estado), ())
             ORDER BY tipo, estado
            """,
            new { periodo.Desde, periodo.Hasta, finales }, ct))).AsList();
        var total = filas.Single(f => f.Tipo is null);
        return new(
            [.. filas.Where(f => f.Tipo is not null).Select(f => new ConteoTramites(
                EnumBd.Parse<TipoTramite>(f.Tipo!), EnumBd.Parse<EstadoTramite>(f.Estado!), f.Tramites))],
            total.Tramites, total.TerminadosConTiempo, total.MedianaDias, total.PromedioDias);
    }

    private static object ArgumentosFiltroEstadisticas(FiltroServicios filtro)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        return new
        {
            zona = filtro.Zona is { } z ? EnumBd.Texto(z) : null,
            uso = filtro.Uso is { } u ? EnumBd.Texto(u) : null,
        };
    }
}
