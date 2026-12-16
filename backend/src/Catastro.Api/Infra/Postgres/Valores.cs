using Catastro.Api.Dominio.Catalogos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Core;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>Propuestas de zonas y valores y captura de la cédula (0043).</summary>
public sealed partial class PgTx
{
    private sealed record FilaOpcion(long Id, string Nombre, string? Detalle);

    private async Task<IReadOnlyList<OpcionValor>> Opciones(string sql, CancellationToken ct) =>
        [.. (await Conexion.QueryAsync<FilaOpcion>(Cmd(sql, null, ct))).Select(f => new OpcionValor(f.Id, f.Nombre, f.Detalle))];

    private sealed record FilaCalleBuscada(
        long Tramo, long CalleId, long? ColoniaId, string Nombre, string? Colonia, string? ValorMin, string? ValorMax, int Tramos,
        double Oeste, double Sur, double Este, double Norte);

    /// <summary>RF-VAL-01: calles por nombre (sin acentos), agrupadas por colonia como las elige el mapa.</summary>
    public Task<IReadOnlyList<CalleBuscada>> BuscarCallesValor(string texto, CancellationToken ct = default) =>
        CallesValor("cartografia.sin_acentos(c.nombre) ILIKE cartografia.sin_acentos(@patron)", new { patron = PatronPredios(texto) }, ct);

    /// <summary>#1210: una calle dentro de su colonia, como la da la búsqueda.</summary>
    private async Task<CalleBuscada?> CalleValor(long calle, long colonia, CancellationToken ct) =>
        (await CallesValor("t.calle_id = @calle AND t.colonia_id = @colonia", new { calle, colonia }, ct)).SingleOrDefault();

    private async Task<IReadOnlyList<CalleBuscada>> CallesValor(string filtro, object parametros, CancellationToken ct) =>
        [.. (await Conexion.QueryAsync<FilaCalleBuscada>(Cmd(
            $"""
            SELECT min(t.tramo_id) AS tramo, t.calle_id, t.colonia_id, c.nombre, col.nombre AS colonia,
                   min(v.valor_m2)::text AS valor_min, max(v.valor_m2)::text AS valor_max, count(DISTINCT t.tramo_id)::int AS tramos,
                   ST_XMin(ST_Extent(t.geom)) AS oeste, ST_YMin(ST_Extent(t.geom)) AS sur,
                   ST_XMax(ST_Extent(t.geom)) AS este, ST_YMax(ST_Extent(t.geom)) AS norte
              FROM cartografia.tramo_calle t
              JOIN cartografia.calle c USING (calle_id)
              LEFT JOIN cartografia.colonia col USING (colonia_id)
              LEFT JOIN cartografia.valor_suelo v ON v.tramo_id = t.tramo_id AND v.autorizado AND v.vigencia @> catalogo.hoy()
             WHERE {filtro}
             GROUP BY t.calle_id, t.colonia_id, c.nombre, col.nombre
             ORDER BY c.nombre, col.nombre NULLS LAST
             LIMIT 20
            """,
            parametros,
            ct)))
            .Select(f => new CalleBuscada(f.Tramo, f.CalleId, f.ColoniaId, f.Nombre, f.Colonia, f.ValorMin, f.ValorMax, f.Tramos, [f.Oeste, f.Sur, f.Este, f.Norte]))];

    public async Task<CatalogoValores> CatalogoValores(IReadOnlyList<string> servicios, CancellationToken ct = default) => new(
        await Opciones("SELECT colonia_id AS id, nombre || ' · ' || codigo_postal AS nombre, NULL::text AS detalle FROM cartografia.colonia ORDER BY nombre", ct),
        await Opciones(
            """
            SELECT t.tipologia_id::bigint AS id, t.descripcion AS nombre, v.valor_m2::text AS detalle
              FROM catalogo.tipologia_construccion t
              LEFT JOIN catalogo.valor_construccion v ON v.tipologia_id = t.tipologia_id AND v.vigencia @> catalogo.hoy()
             ORDER BY t.descripcion
            """,
            ct),
        await Opciones("SELECT region_id AS id, 'Región ' || zona || '-' || numero || coalesce(' · ' || nombre, '') AS nombre, tipo_zona::text AS detalle FROM cartografia.region ORDER BY zona, numero", ct),
        servicios);

    private sealed record FilaTramoValor(long CalleId, long? ColoniaId);

    /// <summary>RF-VAL-01: deriva calle y colonia desde un tramo en el servidor (sin confiar en el cliente).</summary>
    public async Task<(long CalleId, long? ColoniaId)?> TramoParaValor(long tramoId, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaTramoValor>(Cmd(
            "SELECT calle_id, colonia_id FROM cartografia.tramo_calle WHERE tramo_id = @tramoId",
            new { tramoId },
            ct));
        return f is null ? null : (f.CalleId, f.ColoniaId);
    }

    /// <summary>
    /// #696: la fecha de inicio más reciente de un valor de suelo (colonia o calle) o de construcción (tipología) ya aprobado.
    /// <c>decidir_propuesta</c> rechaza una propuesta que empiece ese día o antes.
    /// </summary>
    public Task<DateOnly?> UltimoInicioValor(string tipo, long objetivo, CancellationToken ct = default) =>
        UltimoInicioValor(tipo, objetivo, null, ct);

    public Task<DateOnly?> UltimoInicioValor(string tipo, long objetivo, long? calleId, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<DateOnly?>(Cmd(
            tipo == "suelo"
                ? """
                  SELECT max(lower(s.vigencia)) FROM cartografia.valor_suelo s
                    JOIN cartografia.tramo_calle t ON t.tramo_id = s.tramo_id
                   WHERE t.colonia_id = @objetivo
                     AND (@calleId::bigint IS NULL OR t.calle_id = @calleId)
                  """
                : "SELECT max(lower(vigencia)) FROM catalogo.valor_construccion WHERE tipologia_id = @objetivo",
            new { objetivo, calleId },
            ct));

    public Task<string?> NombreObjetivoValor(string tipo, long objetivo, CancellationToken ct = default) =>
        NombreObjetivoValor(tipo, objetivo, null, ct);

    public Task<string?> NombreObjetivoValor(string tipo, long objetivo, long? calleId, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            """
            SELECT CASE WHEN @tipo = 'suelo' AND @calleId::bigint IS NOT NULL THEN (
                            SELECT 'la calle ' || ca.nombre || ' en la colonia ' || col.nombre
                              FROM cartografia.calle ca, cartografia.colonia col
                             WHERE ca.calle_id = @calleId AND col.colonia_id = @objetivo)
                        WHEN @tipo IN ('suelo', 'servicio') THEN (SELECT 'la colonia ' || nombre FROM cartografia.colonia WHERE colonia_id = @objetivo)
                        WHEN @tipo = 'construccion' THEN (SELECT descripcion FROM catalogo.tipologia_construccion WHERE tipologia_id = @objetivo)
                        WHEN @tipo IN ('zona', 'manzana') THEN (SELECT 'Región ' || zona || '-' || numero FROM cartografia.region WHERE region_id = @objetivo) END
            """,
            new { tipo, objetivo, calleId },
            ct));

    public Task<string?> MotivoNoManzana(long region, string numero, string geojson, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT cartografia.motivo_no_manzana(@region, @numero, ST_SetSRID(ST_GeomFromGeoJSON(@geojson), 4326))", new { region, numero, geojson }, ct));

    public Task<string?> MotivoNoRegion(long? region, string geojson, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT cartografia.motivo_no_region(@region, ST_SetSRID(ST_GeomFromGeoJSON(@geojson), 4326))", new { region, geojson }, ct));

    public Task<string?> ZonaDeRegion(long region, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT zona FROM cartografia.region WHERE region_id = @region", new { region }, ct));

    public Task<bool> PropuestaManzanaPendiente(long ot, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM catalogo.propuesta_valor WHERE tipo = 'manzana' AND estado = 'por_autorizar' AND datos ->> 'ot_id' = @ot::text)",
            new { ot },
            ct));

    public Task<bool> NumeroManzanaPendiente(long region, string numero, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (
                SELECT 1 FROM catalogo.propuesta_valor
                 WHERE tipo = 'manzana' AND estado = 'por_autorizar'
                   AND datos ->> 'region_id' = @region::text AND datos ->> 'numero' = @numero)
            """, new { region, numero }, ct));

    /// <summary>Ya espera al Director una propuesta del mismo tipo con los mismos datos.</summary>
    public Task<bool> PropuestaIgualPendiente(string tipo, string datos, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM catalogo.propuesta_valor WHERE tipo = @tipo AND estado = 'por_autorizar' AND datos = @datos::jsonb)",
            new { tipo, datos },
            ct));

    public Task<long> CrearPropuestaValor(string tipo, string datos, string descripcion, string motivo, DateOnly desde, UsuarioId por, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO catalogo.propuesta_valor (tipo, datos, descripcion, motivo, desde, afectados, propuesta_por)
            VALUES (@tipo, @datos::jsonb, @descripcion, @motivo, @desde, coalesce(catalogo.impacto_propuesta(@tipo, @datos::jsonb), 0), @por)
            RETURNING propuesta_id
            """,
            new { tipo, datos, descripcion, motivo, desde, por = por.Valor },
            ct));

    private sealed record FilaPropuestaValor(
        long PropuestaId, string Tipo, string Descripcion, string Motivo, DateOnly Desde, int Afectados, string Estado, string? MotivoDecision, bool Anulable, bool Mia, DateTime PropuestaEn,
        string? Poligono, string? Lote, long? RegionId, string? Actual, string? PropuestaPor,
        long? CorrigeObjetivo, string? CorrigeValor, string? CorrigeZona, string? CorrigeServicio, bool? CorrigeDisponible, long? CorrigeCalle);

    private static double[][]? Anillo(string? json) => json is null ? null : System.Text.Json.JsonSerializer.Deserialize<double[][]>(json);

    public async Task<IReadOnlyList<PropuestaValor>> PropuestasValor(string? estado, long? id, CancellationToken ct = default)
    {
        var filas = (await Conexion.QueryAsync<FilaPropuestaValor>(Cmd(
            """
            SELECT v.propuesta_id, v.tipo, v.descripcion, v.motivo, v.desde, v.afectados, v.estado,
                   coalesce(v.motivo_anulacion, v.motivo_decision) AS motivo_decision,
                   (v.estado = 'aprobada' AND v.tipo IN ('suelo', 'construccion') AND v.desde > catalogo.hoy()) AS anulable,
                   v.propuesta_por = seguridad.usuario_actual() AS mia, v.propuesta_en,
                   CASE WHEN v.tipo = 'manzana' THEN ((v.datos ->> 'geojson')::jsonb -> 'coordinates' -> 0)::text END AS poligono,
                   (SELECT (ST_AsGeoJSON(op.lotes[1], 7)::jsonb -> 'coordinates' -> 0)::text
                      FROM tramites.ot_predio op
                     WHERE v.tipo = 'manzana' AND op.ot_id = (v.datos ->> 'ot_id')::bigint AND cardinality(op.lotes) > 0
                     ORDER BY op.rol DESC LIMIT 1) AS lote,
                   CASE WHEN v.tipo = 'manzana' THEN (v.datos ->> 'region_id')::bigint END AS region_id,
                   CASE WHEN v.estado = 'por_autorizar' THEN catalogo.valor_actual_propuesta(v.tipo, v.datos) END AS actual,
                   coalesce(nullif(concat_ws(' ', pp.nombres, pp.apellido_paterno), ''), pu.correo::text) AS propuesta_por,
                   -- #1210: lo que propuso, para corregirlo; solo en sus devueltas y en lo que se propone con un formulario.
                   c.objetivo AS corrige_objetivo, c.datos ->> 'valor_m2' AS corrige_valor, c.datos ->> 'tipo_zona' AS corrige_zona,
                   c.datos ->> 'servicio' AS corrige_servicio, (c.datos ->> 'disponible')::boolean AS corrige_disponible,
                   (c.datos ->> 'calle_id')::bigint AS corrige_calle
              FROM catalogo.propuesta_valor v
              LEFT JOIN LATERAL (
                    SELECT v.datos, coalesce(v.datos ->> 'colonia_id', v.datos ->> 'tipologia_id', v.datos ->> 'region_id')::bigint AS objetivo
                     WHERE v.estado = 'devuelta' AND v.propuesta_por = seguridad.usuario_actual()
                       AND v.tipo IN ('suelo', 'construccion', 'zona', 'servicio')) c ON true
              LEFT JOIN seguridad.usuario pu ON pu.usuario_id = v.propuesta_por
              LEFT JOIN padron.persona pp ON pp.persona_id = pu.persona_id
             WHERE (@estado::text IS NULL OR v.estado = @estado) AND (@id::bigint IS NULL OR v.propuesta_id = @id)
             ORDER BY v.propuesta_id DESC LIMIT 200
            """,
            new { estado, id },
            ct))).ToList();
        var propuestas = new List<PropuestaValor>(filas.Count);
        foreach (var f in filas)
        {
            CorreccionValor? correccion = null;
            if (f.CorrigeObjetivo is { } objetivo)
            {
                var calle = f.CorrigeCalle is { } calleId ? await CalleValor(calleId, objetivo, ct) : null;
                correccion = new CorreccionValor(objetivo, f.CorrigeValor, f.CorrigeZona, f.CorrigeServicio, f.CorrigeDisponible, calle);
            }
            propuestas.Add(new PropuestaValor(
                f.PropuestaId, f.Tipo, f.Descripcion, f.Motivo, f.Desde, f.Afectados, f.Estado, f.MotivoDecision, f.Mia, Utc(f.PropuestaEn),
                Anillo(f.Poligono), Anillo(f.Lote), f.RegionId, f.Anulable, f.Actual, f.PropuestaPor, correccion));
        }
        return propuestas;
    }

    /// <summary>#696: anula un valor futuro aprobado; null si se pudo, si no el motivo.</summary>
    public Task<string?> AnularPropuestaValor(long id, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT catalogo.anular_propuesta(@id, @motivo)", new { id, motivo }, ct));

    /// <summary>#696: la región donde cae una manzana nueva: la que cubre un punto de su polígono.</summary>
    public Task<long?> RegionDePoligono(string geojson, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            SELECT r.region_id FROM cartografia.region r
             WHERE ST_Covers(r.geom, ST_PointOnSurface(ST_SetSRID(ST_GeomFromGeoJSON(@geojson), 4326)))
             ORDER BY upper_inf(r.vigencia) DESC, r.region_id LIMIT 1
            """,
            new { geojson },
            ct));

    public Task<string?> DecidirPropuestaValor(long id, string estado, string? motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT catalogo.decidir_propuesta(@id, @estado, @motivo)", new { id, estado, motivo }, ct));

    public Task RefrescarServicios(CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("SELECT auditoria.refrescar_vistas('servicios')", null, ct));

    // -----------------------------------------------------------------
    // Captura de la cédula (RF-TRA-11)
    // -----------------------------------------------------------------

    public Task<string?> CapturaCedula(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT datos::text FROM tramites.captura_cedula WHERE tramite_id = @id", new { id = tramite.Valor }, ct));

    public Task GuardarCaptura(TramiteId tramite, string datos, UsuarioId por, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.captura_cedula (tramite_id, datos, capturada_por) VALUES (@id, @datos::jsonb, @por)
            ON CONFLICT (tramite_id) DO UPDATE SET datos = excluded.datos, capturada_por = excluded.capturada_por, capturada_en = now()
            """,
            new { id = tramite.Valor, datos, por = por.Valor },
            ct));

    public Task<bool> TieneCaptura(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS (SELECT 1 FROM tramites.captura_cedula WHERE tramite_id = @id)", new { id = tramite.Valor }, ct));

    public Task AplicarCaptura(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("SELECT tramites.aplicar_captura(@id)", new { id = tramite.Valor }, ct));

    private sealed record FilaPredioCaptura(long PredioId, string TipoPredio, string Uso, string? EstadoFisico, string? TipoSuelo);

    private sealed record FilaConstruccionCaptura(long Id, short TipologiaId, string Estado, string Terminacion, short Anio, decimal AreaM2, short Niveles);

    /// <summary>Lo que hoy tiene el predio del trámite, como punto de partida de la captura.</summary>
    public async Task<(string TipoPredio, DatosCaptura Datos)?> PredioParaCaptura(TramiteId tramite, CancellationToken ct = default)
    {
        var p = await Conexion.QuerySingleOrDefaultAsync<FilaPredioCaptura>(Cmd(
            """
            SELECT p.predio_id, p.tipo_predio::text AS tipo_predio, p.uso::text AS uso, p.estado_fisico::text AS estado_fisico, p.tipo_suelo::text AS tipo_suelo
              FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
             WHERE tp.tramite_id = @id ORDER BY p.predio_id LIMIT 1
            """,
            new { id = tramite.Valor },
            ct));
        if (p is null)
        {
            return null;
        }
        var coeficientes = await Conexion.QueryAsync<short>(Cmd(
            "SELECT coeficiente_id FROM cartografia.predio_coeficiente JOIN catalogo.coeficiente USING (coeficiente_id) WHERE predio_id = @p AND aplica_a = 'terreno' ORDER BY 1",
            new { p = p.PredioId },
            ct));
        var construcciones = await Conexion.QueryAsync<FilaConstruccionCaptura>(Cmd(
            """
            SELECT construccion_id AS id, tipologia_id, estado_conservacion AS estado, terminacion_obra AS terminacion, anio_construccion AS anio, area_m2, niveles
              FROM cartografia.construccion WHERE predio_id = @p AND vigente ORDER BY construccion_id
            """,
            new { p = p.PredioId },
            ct));
        return (p.TipoPredio, new DatosCaptura(
            p.Uso, p.EstadoFisico, p.TipoSuelo, [.. coeficientes],
            [.. construcciones.Select(c => new ConstruccionCaptura(c.Id, c.TipologiaId, c.Estado, c.Terminacion, c.Anio, c.AreaM2, c.Niveles))]));
    }

    private sealed record FilaCoeficiente(short Id, string Causa, string Clave, decimal Factor);

    private sealed record FilaTipologia(short Id, string Nombre, decimal? ValorM2);

    public async Task<(IReadOnlyList<CoeficienteCaptura> Coeficientes, IReadOnlyList<TipologiaCaptura> Tipologias)> CatalogoCaptura(CancellationToken ct = default) => (
        [.. (await Conexion.QueryAsync<FilaCoeficiente>(Cmd(
            "SELECT coeficiente_id AS id, causa, clave, factor FROM catalogo.coeficiente WHERE aplica_a = 'terreno' ORDER BY causa, clave", null, ct)))
            .Select(f => new CoeficienteCaptura(f.Id, EtiquetasCaptura.Coeficiente(f.Causa, f.Clave), f.Factor))],
        [.. (await Conexion.QueryAsync<FilaTipologia>(Cmd(
            """
            SELECT t.tipologia_id AS id, t.descripcion AS nombre, v.valor_m2
              FROM catalogo.tipologia_construccion t
              LEFT JOIN catalogo.valor_construccion v ON v.tipologia_id = t.tipologia_id AND v.vigencia @> catalogo.hoy()
             ORDER BY t.descripcion
            """,
            null,
            ct))).Select(f => new TipologiaCaptura(f.Id, f.Nombre, f.ValorM2 is { } v ? Dinero.Nuevo(v) : null))]);
}
