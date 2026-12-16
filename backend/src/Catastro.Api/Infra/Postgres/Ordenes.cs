using System.Globalization;
using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Ordenes;
using Catastro.Core.Predios;
using Catastro.Core.Tramites;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoOrdenes</c> sobre la transacción: órdenes de trabajo, borradores y alta del predio (portado de
/// infra/postgres/ordenes.rs). Abrir la OT está en <c>IRepoAperturaMovimientos</c> (Tramites.cs).
/// </summary>
public sealed partial class PgTx : IRepoOrdenes
{
    /// <summary>Geometría de entrada: un Polygon GeoJSON en WGS84.</summary>
    private const string GeomOrden = "ST_SetSRID(ST_GeomFromGeoJSON(@geojson), 4326)";

    /// <summary>Anillos exteriores de un JSON <c>[[[lng, lat], …], …]</c> (con vértice de cierre), sin el cierre.</summary>
    private static List<double[][]> AnillosOrden(string json)
    {
        double[][][]? v;
        try
        {
            v = JsonSerializer.Deserialize<double[][][]>(json);
        }
        catch (JsonException)
        {
            v = null;
        }
        return [.. (v ?? []).Select(a => a.Length > 0 ? a[..^1] : a)];
    }

    /// <summary>Los triggers de PostGIS (P0001..P0003) y la clave única dan un motivo para el Director.</summary>
    private static async Task<string?> RechazoOrden(Func<Task> f)
    {
        try
        {
            await f();
            return null;
        }
        catch (PostgresException e) when (e.SqlState.StartsWith("P000", StringComparison.Ordinal))
        {
            return e.MessageText;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return "Otro predio tomó esa clave mientras tanto; vuelve a autorizar";
        }
    }

    /// <summary>El historial de geometría (fn_predio_geom_hist) toma la OT de aquí.</summary>
    private async Task MarcarOrdenTrabajo(long ot, CancellationToken ct) =>
        await Conexion.ExecuteScalarAsync(Cmd(
            "SELECT set_config('app.ot_id', @ot, true)", new { ot = ot.ToString(CultureInfo.InvariantCulture) }, ct));

    private async Task FichaMovimiento(PredioId predio, TramiteId tramite, string causa, CancellationToken ct) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.ficha_catastral (predio_id, tramite_id, movimiento, causa)
            SELECT @predio, @tramite, tipo::text::catalogo.movimiento, @causa FROM tramites.tramite WHERE tramite_id = @tramite
            """,
            new { predio = predio.Valor, tramite = tramite.Valor, causa },
            ct));

    public Task<bool> EnMunicipio(double lng, double lat, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM cartografia.limite_municipal
                            WHERE ST_DWithin(geom::geography, ST_SetSRID(ST_MakePoint(@lng, @lat), 4326)::geography, 50))
            """,
            new { lng, lat },
            ct));

    public async Task<Catastro.Core.Predios.Colonia?> ColoniaDelPunto(double lng, double lat, long? preferida = null, CancellationToken ct = default)
    {
        var f = await Conexion.QueryFirstOrDefaultAsync<FilaPredioColonia>(Cmd(
            """
            WITH p AS (SELECT ST_SetSRID(ST_MakePoint(@lng, @lat), 4326) AS g)
            SELECT c.colonia_id, c.nombre, coalesce(c.codigo_postal::text, '') AS codigo_postal,
                   ST_XMin(c.geom) AS x0, ST_YMin(c.geom) AS y0, ST_XMax(c.geom) AS x1, ST_YMax(c.geom) AS y1
              FROM cartografia.colonia c, p
             WHERE ST_DWithin(c.geom::geography, p.g::geography, 50)
             ORDER BY c.colonia_id = @preferida DESC NULLS LAST, ST_Distance(c.geom::geography, p.g::geography), c.nombre
             LIMIT 1
            """,
            new { lng, lat, preferida },
            ct));
        return f is null ? null : new(f.ColoniaId, f.Nombre, f.CodigoPostal, [f.X0, f.Y0, f.X1, f.Y1]);
    }

    public async Task<(string Campo, string Mensaje)?> ValidarCalles(long? calle, long[] entreCalles, double[]? punto, CancellationToken ct = default)
    {
        var todas = calle is { } c ? [c, .. entreCalles] : entreCalles;
        var lejos = await Conexion.QueryAsync<long>(Cmd(
            """
            SELECT id FROM unnest(@todas) AS id
             WHERE NOT EXISTS (SELECT 1 FROM cartografia.tramo_calle t WHERE t.calle_id = id
                                 AND (@lng::float8 IS NULL OR ST_DWithin(t.geom::geography, ST_SetSRID(ST_MakePoint(@lng, @lat), 4326)::geography, 500)))
            """,
            new { todas, lng = punto?[0], lat = punto?[1] },
            ct));
        if (lejos.ToHashSet() is { Count: > 0 } malas)
        {
            return calle is { } k && malas.Contains(k)
                ? ("calle_id", "Esa calle no está cerca del punto que marcaste; elige otra o escríbela como referencia")
                : ("entre_calles", "Una de las calles no está cerca del punto que marcaste");
        }
        return null;
    }

    public Task<string?> AltaIgualAbierta(UsuarioId usuario, string tipoPredio, decimal? superficieM2, long? colonia, string domicilio, double[]? punto, CancellationToken ct = default) =>
        Conexion.QueryFirstOrDefaultAsync<string?>(Cmd(
            """
            SELECT t.folio FROM tramites.tramite t
              JOIN tramites.tramite_predio tp USING (tramite_id)
              JOIN cartografia.predio p USING (predio_id)
             WHERE t.solicitante_id = @usuario AND t.tipo = 'alta' AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
               AND p.tipo_predio = @tipoPredio::text::catalogo.tipo_predio AND p.superficie_m2 IS NOT DISTINCT FROM @superficieM2::numeric
               AND p.colonia_id IS NOT DISTINCT FROM @colonia AND lower(p.domicilio_declarado) = lower(@domicilio)
               AND ST_X(p.punto_referencia) IS NOT DISTINCT FROM @lng::float8 AND ST_Y(p.punto_referencia) IS NOT DISTINCT FROM @lat::float8
             LIMIT 1
            """,
            new { usuario = usuario.Valor, tipoPredio, superficieM2, colonia, domicilio, lng = punto?[0], lat = punto?[1] },
            ct));

    public async Task<PredioId> CrearPredioEnTramite(string tipoPredio, decimal? superficieM2, long? colonia, string domicilio, double[]? punto, string? terreno, long? calle, long[]? entreCalles, string? numeroExterior, CancellationToken ct = default) =>
        // `solicitado_por` sale de app.usuario_id (default): la política predio_alta_ver lo deja ver.
        new(await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO cartografia.predio (tipo_predio, superficie_m2, colonia_id, domicilio_declarado, punto_referencia, terreno_declarado,
                                            calle_declarada_id, entre_calles_declaradas, numero_exterior_declarado)
            VALUES (@tipoPredio::text::catalogo.tipo_predio, @superficieM2, @colonia, @domicilio,
                    CASE WHEN @lng::float8 IS NULL THEN NULL ELSE ST_SetSRID(ST_MakePoint(@lng::float8, @lat::float8), 4326) END,
                    @terreno, @calle, @entre, @numeroExterior) RETURNING predio_id
            """,
            new { tipoPredio, superficieM2, colonia, domicilio, lng = punto?[0], lat = punto?[1], terreno, calle, entre = entreCalles is { Length: > 0 } ? entreCalles : null, numeroExterior },
            ct)));

    private sealed record FilaOrdenResumen(
        long OtId,
        string Estado,
        string Tipo,
        string Folio,
        string Titular,
        string? Colonia,
        DateTime FechaApertura,
        string? Editor);

    public async Task<IReadOnlyList<ResumenOt>> ListarOrdenesTrabajo(IReadOnlyList<EstadoOt> estados, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(estados);
        var filas = await Conexion.QueryAsync<FilaOrdenResumen>(Cmd(
            """
            SELECT o.ot_id, o.estado::text AS estado, o.tipo::text AS tipo, t.folio,
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS titular,
                   c.nombre AS colonia, o.fecha_apertura,
                   coalesce(nullif(concat_ws(' ', ep.nombres, ep.apellido_paterno), ''), eu.correo::text) AS editor
              FROM tramites.orden_trabajo o
              JOIN tramites.tramite t USING (tramite_id)
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
              LEFT JOIN LATERAL (SELECT predio_id FROM tramites.ot_predio WHERE ot_id = o.ot_id
                                  ORDER BY predio_id LIMIT 1) op ON true
              LEFT JOIN cartografia.predio p ON p.predio_id = op.predio_id
              LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
              LEFT JOIN seguridad.usuario eu ON eu.usuario_id = CASE
                    WHEN t.tipo = 'alta' AND o.estado NOT IN ('cerrada', 'cancelada')
                    THEN coalesce(t.asignado_a, o.editor_id, o.abierta_por) ELSE o.editor_id END
              LEFT JOIN padron.persona ep ON ep.persona_id = eu.persona_id
             WHERE o.estado::text = ANY(@estados)
             ORDER BY o.fecha_apertura
            """,
            new { estados = estados.Select(e => EnumBd.Texto(e)).ToArray() },
            ct));
        return [.. filas.Select(f => new ResumenOt(
            f.OtId, EnumBd.Parse<EstadoOt>(f.Estado), f.Tipo, f.Folio, f.Titular, f.Colonia, Utc(f.FechaApertura), f.Editor))];
    }

    private sealed record FilaOrdenDetalle(
        long OtId,
        long TramiteId,
        string Estado,
        string Tipo,
        string Folio,
        string TipoTramite,
        string Titular,
        string? Colonia,
        DateTime FechaApertura,
        long AbiertaPor,
        long? EditorId,
        string? Observaciones,
        string? Editor,
        string? DomicilioDeclarado,
        string? ZonaPropuesta,
        string? MotivoZona,
        string? ZonaActual,
        double? X0,
        double? Y0,
        double? X1,
        double? Y1,
        double? Px,
        double? Py,
        string? TerrenoDeclarado,
        long? CercanaId,
        string? CercanaNumero,
        int? CercanaDistancia);

    private sealed record FilaOrdenPredio(
        long PredioId,
        Guid UuidPublico,
        string Rol,
        string? Clave,
        string Estado,
        decimal? Superficie,
        string Contorno,
        string Lotes);

    public async Task<DetalleOt?> DetalleOrdenTrabajo(long id, CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleOrDefaultAsync<FilaOrdenDetalle>(Cmd(
            """
            SELECT o.ot_id, o.tramite_id, o.estado::text AS estado, o.tipo::text AS tipo, t.folio, t.tipo::text AS tipo_tramite,
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS titular,
                   c.nombre AS colonia, o.fecha_apertura, o.abierta_por, eu.usuario_id AS editor_id, o.observaciones,
                   coalesce(nullif(concat_ws(' ', ep.nombres, ep.apellido_paterno), ''), eu.correo::text) AS editor,
                   p.domicilio_declarado, o.tipo_zona::text AS zona_propuesta, o.motivo_zona,
                   coalesce(p.tipo_zona, r.tipo_zona)::text AS zona_actual,
                   coalesce(ST_XMin(ST_Expand(p.punto_referencia, 0.0012)::box2d), ST_XMin(c.geom::box2d)) AS x0,
                   coalesce(ST_YMin(ST_Expand(p.punto_referencia, 0.0012)::box2d), ST_YMin(c.geom::box2d)) AS y0,
                   coalesce(ST_XMax(ST_Expand(p.punto_referencia, 0.0012)::box2d), ST_XMax(c.geom::box2d)) AS x1,
                   coalesce(ST_YMax(ST_Expand(p.punto_referencia, 0.0012)::box2d), ST_YMax(c.geom::box2d)) AS y1,
                   ST_X(p.punto_referencia) AS px, ST_Y(p.punto_referencia) AS py, p.terreno_declarado,
                   mc.manzana_id AS cercana_id, mc.numero AS cercana_numero, mc.distancia AS cercana_distancia
              FROM tramites.orden_trabajo o
              JOIN tramites.tramite t USING (tramite_id)
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
              LEFT JOIN LATERAL (SELECT predio_id FROM tramites.ot_predio WHERE ot_id = o.ot_id
                                  ORDER BY predio_id LIMIT 1) op ON true
              LEFT JOIN cartografia.predio p ON p.predio_id = op.predio_id
              LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
              LEFT JOIN cartografia.manzana zz ON zz.manzana_id = p.manzana_id
              LEFT JOIN cartografia.region r ON r.region_id = zz.region_id
              LEFT JOIN seguridad.usuario eu ON eu.usuario_id = CASE
                    WHEN t.tipo = 'alta' AND o.estado NOT IN ('cerrada', 'cancelada')
                    THEN coalesce(t.asignado_a, o.editor_id, o.abierta_por) ELSE o.editor_id END
              LEFT JOIN padron.persona ep ON ep.persona_id = eu.persona_id
              -- Alta sin manzana: la más cercana al punto del ciudadano, a 100 m o menos. La caja usa el índice
              -- GiST y cabe en la que encuadra el mapa (0.0012°); la distancia se mide en metros (UTM 15N).
              LEFT JOIN LATERAL (
                    SELECT m.manzana_id, m.numero::text AS numero, round(d.metros)::int AS distancia
                      FROM cartografia.manzana m,
                           LATERAL (SELECT ST_Distance(ST_Transform(m.geom, 32615), ST_Transform(p.punto_referencia, 32615)) AS metros) d
                     WHERE t.tipo = 'alta' AND p.manzana_id IS NULL AND p.punto_referencia IS NOT NULL
                       AND m.geom && ST_Expand(p.punto_referencia, 0.0012)
                       AND d.metros <= 100
                     ORDER BY d.metros, m.manzana_id
                     LIMIT 1) mc ON true
             WHERE o.ot_id = @id
            """,
            new { id },
            ct));
        if (r is null)
        {
            return null;
        }
        var predios = (await Conexion.QueryAsync<FilaOrdenPredio>(Cmd(
                """
                SELECT op.predio_id, p.uuid_publico, op.rol, p.clave_catastral::text AS clave, p.estado::text AS estado,
                       coalesce(p.superficie_calc_m2, p.superficie_m2) AS superficie,
                       (SELECT coalesce(jsonb_agg(ST_AsGeoJSON(d.geom, 7)::jsonb -> 'coordinates' -> 0), '[]')
                          FROM ST_Dump(p.geom) d)::text AS contorno,
                       (SELECT coalesce(jsonb_agg(ST_AsGeoJSON(x, 7)::jsonb -> 'coordinates' -> 0 ORDER BY i), '[]')
                          FROM unnest(op.lotes) WITH ORDINALITY u(x, i))::text AS lotes
                  FROM tramites.ot_predio op JOIN cartografia.predio p USING (predio_id)
                 WHERE op.ot_id = @id
                 ORDER BY op.rol DESC, op.predio_id
                """,
                new { id },
                ct)))
            .Select(p => new PredioOt(
                new PredioId(p.PredioId), p.UuidPublico, EnumBd.Parse<RolOt>(p.Rol), p.Clave, p.Estado, p.Superficie,
                AnillosOrden(p.Contorno), AnillosOrden(p.Lotes)))
            .ToList();
        var oposicion = await OposicionDeTramite(new TramiteId(r.TramiteId), ct);
        var propuesta = await Conexion.QuerySingleOrDefaultAsync<FilaPropuestaManzanaOt>(Cmd(
            """
            SELECT propuesta_id AS id, descripcion, propuesta_en
              FROM catalogo.propuesta_valor
             WHERE tipo = 'manzana' AND estado = 'por_autorizar' AND datos ->> 'ot_id' = @id::text
             ORDER BY propuesta_id DESC
             LIMIT 1
            """,
            new { id },
            ct));
        // #506: lo que declaró el solicitante y la calle del tramo más cercano al lote trazado (la que tendrá al activarse).
        var calle = await Conexion.QuerySingleOrDefaultAsync<FilaCalleDeclarada>(Cmd(
            """
            SELECT p.calle_declarada_id, c.nombre AS calle,
                   coalesce((SELECT array_agg(e.nombre ORDER BY array_position(p.entre_calles_declaradas, e.calle_id))
                               FROM cartografia.calle e WHERE e.calle_id = ANY (p.entre_calles_declaradas)), '{}') AS entre,
                   f.calle_id AS trazo_id, f.nombre AS trazo
              FROM tramites.orden_trabajo o
              JOIN tramites.tramite_predio tp ON tp.tramite_id = o.tramite_id
              JOIN cartografia.predio p ON p.predio_id = tp.predio_id
              LEFT JOIN cartografia.calle c ON c.calle_id = p.calle_declarada_id
              LEFT JOIN LATERAL (
                  SELECT k.calle_id, k.nombre
                    FROM tramites.ot_predio op
                    CROSS JOIN LATERAL (SELECT t.calle_id FROM cartografia.tramo_calle t
                                         ORDER BY t.geom <-> ST_PointOnSurface(op.lotes[1]) LIMIT 1) n
                    JOIN cartografia.calle k ON k.calle_id = n.calle_id
                   WHERE op.ot_id = o.ot_id AND cardinality(op.lotes) > 0
                   ORDER BY op.rol DESC LIMIT 1) f ON true
             WHERE o.ot_id = @id AND (p.calle_declarada_id IS NOT NULL OR cardinality(p.entre_calles_declaradas) > 0)
             LIMIT 1
            """,
            new { id },
            ct));
        double[]? caja = (r.X0, r.Y0, r.X1, r.Y1) is (double a, double b, double c, double d) ? [a, b, c, d] : null;
        double[]? punto = (r.Px, r.Py) is (double x, double y) ? [x, y] : null;
        var zona = (r.ZonaPropuesta, r.MotivoZona) is (string z, string motivo)
            ? new CambioZona(r.ZonaActual is null ? null : EnumBd.Parse<TipoZona>(r.ZonaActual), EnumBd.Parse<TipoZona>(z), motivo)
            : null;
        return new DetalleOt(
            new ResumenOt(r.OtId, EnumBd.Parse<EstadoOt>(r.Estado), r.Tipo, r.Folio, r.Titular, r.Colonia, Utc(r.FechaApertura), r.Editor),
            EnumBd.Parse<TipoTramite>(r.TipoTramite),
            new UsuarioId(r.AbiertaPor),
            r.EditorId is { } e ? new UsuarioId(e) : null,
            r.Observaciones,
            predios,
            r.DomicilioDeclarado,
            caja,
            oposicion,
            zona,
            punto,
            r.TerrenoDeclarado,
            (r.CercanaId, r.CercanaNumero, r.CercanaDistancia) is (long mid, string num, int dist)
                ? new ManzanaCercana(mid, num, dist)
                : null,
            propuesta is null ? null : new PropuestaManzanaOt(propuesta.Id, propuesta.Descripcion, Utc(propuesta.PropuestaEn)),
            calle is null ? null : new CalleDeclarada(calle.Calle, calle.Entre, calle.Trazo,
                calle is { CalleDeclaradaId: { } declarada, TrazoId: { } trazo } ? declarada == trazo : null))
        { Cambio = r.TipoTramite == "cambio_propietario" ? await CambioDeOrden(id, ct) : null };
    }

    private sealed record FilaCambioOt(string? Motivo, decimal Porcentaje, string Recibe, string? RecibeId, string? Transmite, string? TransmiteId);

    /// <summary>#1063: lo que pidió el solicitante y los dueños vigentes del predio, del de mayor parte al de menor.</summary>
    private async Task<CambioOt> CambioDeOrden(long id, CancellationToken ct)
    {
        var f = await Conexion.QuerySingleAsync<FilaCambioOt>(Cmd(
            """
            SELECT t.motivo_cambio AS motivo, coalesce(t.porcentaje, 100) AS porcentaje,
                   coalesce(r.razon_social, concat_ws(' ', r.nombres, r.apellido_paterno, r.apellido_materno)) AS recibe,
                   coalesce(r.curp::text, r.rfc::text) AS recibe_id,
                   coalesce(tr.razon_social, nullif(concat_ws(' ', tr.nombres, tr.apellido_paterno, tr.apellido_materno), '')) AS transmite,
                   coalesce(tr.curp::text, tr.rfc::text) AS transmite_id
              FROM tramites.orden_trabajo o
              JOIN tramites.tramite t USING (tramite_id)
              JOIN padron.persona r ON r.persona_id = t.titular_id
              LEFT JOIN padron.persona tr ON tr.persona_id = t.transmite_id
             WHERE o.ot_id = @id
            """,
            new { id },
            ct));
        var duenos = await Conexion.QueryAsync<PersonaCambio>(Cmd(
            """
            SELECT coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS nombre,
                   coalesce(pe.curp::text, pe.rfc::text) AS identificador, pp.porcentaje
              FROM tramites.ot_predio op
              JOIN padron.propietario_predio pp ON pp.predio_id = op.predio_id AND upper_inf(pp.vigencia)
              JOIN padron.persona pe ON pe.persona_id = pp.persona_id
             WHERE op.ot_id = @id
             ORDER BY pp.porcentaje DESC, pp.vinculo_id
            """,
            new { id },
            ct));
        return new CambioOt(
            f.Motivo is null ? null : EnumBd.Parse<MotivoCambio>(f.Motivo),
            f.Porcentaje,
            new PersonaCambio(f.Recibe, f.RecibeId),
            f.Transmite is null ? null : new PersonaCambio(f.Transmite, f.TransmiteId),
            [.. duenos]);
    }

    private sealed class FilaCalleDeclarada
    {
        public long? CalleDeclaradaId { get; init; }
        public string? Calle { get; init; }
        public string[] Entre { get; init; } = [];
        public long? TrazoId { get; init; }
        public string? Trazo { get; init; }
    }

    private sealed record FilaPropuestaManzanaOt(long Id, string Descripcion, DateTime PropuestaEn);

    private sealed record FilaOrdenTrabajo(
        long OtId,
        long TramiteId,
        string Estado,
        long AbiertaPor,
        long? EditorId,
        long? AutorizadaPor,
        string? Observaciones,
        string Tipo,
        long? ResponsableId);

    public async Task<OrdenTrabajo?> OrdenTrabajoParaActualizar(long id, CancellationToken ct = default)
    {
        // Bloquea el caso antes de la OT para usar la asignación vigente durante toda la edición.
        var r = await Conexion.QuerySingleOrDefaultAsync<FilaOrdenTrabajo>(Cmd(
            """
            SELECT o.ot_id, t.tramite_id, o.estado::text AS estado, o.abierta_por, o.editor_id, o.autorizada_por,
                   o.observaciones, t.tipo::text AS tipo,
                   CASE WHEN t.tipo = 'alta' AND o.estado NOT IN ('cerrada', 'cancelada')
                        THEN coalesce(t.asignado_a, o.editor_id, o.abierta_por) END AS responsable_id
              FROM tramites.tramite t
              JOIN tramites.orden_trabajo o USING (tramite_id)
             WHERE o.ot_id = @id FOR NO KEY UPDATE OF t FOR UPDATE OF o
            """,
            new { id },
            ct));
        return r is null ? null : new OrdenTrabajo
        {
            Id = r.OtId,
            TramiteId = new TramiteId(r.TramiteId),
            Tipo = EnumBd.Parse<TipoTramite>(r.Tipo),
            Estado = EnumBd.Parse<EstadoOt>(r.Estado),
            AbiertaPor = new UsuarioId(r.AbiertaPor),
            ResponsableId = r.ResponsableId is { } responsable ? new UsuarioId(responsable) : null,
            EditorId = r.EditorId is { } e ? new UsuarioId(e) : null,
            AutorizadaPor = r.AutorizadaPor is { } a ? new UsuarioId(a) : null,
            Observaciones = r.Observaciones,
        };
    }

    public Task GuardarOrdenTrabajo(OrdenTrabajo ot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ot);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.orden_trabajo
               SET estado = @estado::text::catalogo.estado_ot, editor_id = @editor, autorizada_por = @autorizada,
                   observaciones = @observaciones,
                   fecha_cierre = CASE WHEN @estado IN ('cerrada', 'cancelada') THEN now() END
             WHERE ot_id = @id
            """,
            new
            {
                id = ot.Id,
                estado = EnumBd.Texto(ot.Estado),
                editor = ot.EditorId?.Valor,
                autorizada = ot.AutorizadaPor?.Valor,
                observaciones = ot.Observaciones,
            },
            ct));
    }

    public Task<bool> EsDuenoVigente(PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM padron.propietario_predio
                            WHERE predio_id = @predio AND persona_id = seguridad.dueno_actual() AND upper_inf(vigencia))
            """,
            new { predio = predio.Valor },
            ct));

    public Task<string?> MotivoNoMovimiento(TipoTramite tipo, IReadOnlyList<PredioId> predios, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predios);
        return Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT cartografia.motivo_no_movimiento(@tipo, @ids)",
            new { tipo = tipo.Texto(), ids = predios.Select(p => p.Valor).ToArray() },
            ct));
    }

    private sealed record FilaOrdenValidacion(decimal AreaM2, bool DentroMunicipio, string? Manzana, string? Traslape, string? SectorRural);

    public async Task<ValidacionTrazo> ValidarTrazo(IReadOnlyList<PredioId> excluir, string geojson, PredioId? alta, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(excluir);
        var valida = await Conexion.ExecuteScalarAsync<bool>(Cmd($"SELECT ST_IsValid({GeomOrden})", new { geojson }, ct));
        if (!valida)
        {
            return new ValidacionTrazo(false, 0m, false, null, null);
        }
        var f = await Conexion.QuerySingleAsync<FilaOrdenValidacion>(Cmd(
            $"""
            SELECT v.area_m2, v.dentro_municipio, v.manzana, v.traslape,
                   CASE WHEN v.manzana IS NULL AND v.dentro_municipio AND v.traslape IS NULL AND EXISTS (
                       SELECT 1 FROM cartografia.predio p WHERE p.predio_id = @alta AND p.tipo_predio = 'rural'
                   ) THEN (SELECT s.numero FROM cartografia.candidato_sector_rural({GeomOrden}) s) END AS sector_rural
              FROM cartografia.validar_trazo({GeomOrden}, @ids) v
            """,
            new { geojson, ids = excluir.Select(p => p.Valor).ToArray(), alta = alta?.Valor },
            ct));
        return new ValidacionTrazo(true, f.AreaM2, f.DentroMunicipio, f.Manzana, f.Traslape, f.SectorRural);
    }

    public Task CrearSectorRural(long ot, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("SELECT cartografia.crear_sector_rural(@ot)", new { ot }, ct));

    /// <summary>#490: regiones de la más cercana al punto a la más lejana, con el siguiente número de manzana libre.</summary>
    // Clase y no record: Dapper no empata un int[] de Postgres con el parámetro de un constructor.
    private sealed class FilaRegionManzana
    {
        public long Id { get; init; }
        public string Nombre { get; init; } = "";
        public int DistanciaM { get; init; }
        public int? SiguienteNumero { get; init; }
        public IReadOnlyList<int> Ocupados { get; init; } = [];
    }

    public async Task<IReadOnlyList<RegionManzana>> RegionesParaManzana(double lon, double lat, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaRegionManzana>(Cmd(
            """
            WITH punto AS (SELECT ST_SetSRID(ST_MakePoint(@lon, @lat), 4326)::geography AS g),
            usados AS (
                SELECT region_id, numero::int AS n FROM cartografia.manzana WHERE numero ~ '^[0-9]{1,3}$'
                UNION
                SELECT (datos ->> 'region_id')::bigint, (datos ->> 'numero')::int
                  FROM catalogo.propuesta_valor
                 WHERE tipo = 'manzana' AND estado = 'por_autorizar' AND datos ->> 'numero' ~ '^[0-9]{1,3}$'
            )
            SELECT r.region_id AS id,
                   'Región ' || r.zona || '-' || r.numero || coalesce(' · ' || r.nombre, '') AS nombre,
                   round(ST_Distance(r.geom::geography, punto.g))::int AS distancia_m,
                   (SELECT CASE WHEN coalesce(max(u.n), 0) < 999 THEN coalesce(max(u.n), 0) + 1
                                ELSE (SELECT min(c) FROM generate_series(1, 999) c
                                       WHERE NOT EXISTS (SELECT 1 FROM usados x WHERE x.region_id = r.region_id AND x.n = c)) END
                      FROM usados u WHERE u.region_id = r.region_id) AS siguiente_numero,
                   ARRAY(SELECT u.n FROM usados u WHERE u.region_id = r.region_id ORDER BY u.n) AS ocupados
              FROM cartografia.region r, punto
             ORDER BY distancia_m, r.zona, r.numero
            """,
            new { lon, lat },
            ct))).Select(f => new RegionManzana(f.Id, f.Nombre, f.DistanciaM, f.SiguienteNumero, f.Ocupados))];

    public Task<bool> ManzanaValidaEnMunicipio(string geojson, string? lote, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            $"""
            SELECT EXISTS (
                SELECT 1 FROM cartografia.municipio m
                 WHERE m.municipio_id = '040' AND ST_CoveredBy({GeomOrden}, m.geom)
                   AND (@lote::text IS NULL OR ST_CoveredBy(ST_SetSRID(ST_GeomFromGeoJSON(@lote), 4326), ST_Buffer(({GeomOrden})::geography, 0.01)::geometry)))
            """,
            new { geojson, lote },
            ct));

    private sealed record FilaOrdenLotes(bool Encimados, bool? Dentro, decimal? Hueco);

    public async Task<(bool Encimados, bool? Dentro, decimal? HuecoM2)> RevisarLotes(PredioId? origen, IReadOnlyList<string> lotes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lotes);
        var r = await Conexion.QuerySingleAsync<FilaOrdenLotes>(Cmd(
            """
            WITH l AS (SELECT i, ST_SetSRID(ST_GeomFromGeoJSON(x), 4326) AS g
                         FROM unnest(@lotes::text[]) WITH ORDINALITY u(x, i))
            SELECT EXISTS (SELECT 1 FROM l a JOIN l b ON a.i < b.i AND a.g && b.g
                            WHERE ST_Relate(a.g, b.g, '2********')) AS encimados,
                   (SELECT ST_CoveredBy(ST_Union(l.g), ST_Buffer(p.geom::geography, 0.01)::geometry)
                      FROM l, cartografia.predio p WHERE p.predio_id = @origen GROUP BY p.geom) AS dentro,
                   -- #1067: lo que la unión de los lotes deja sin cubrir de la madre, en m² (UTM 15N).
                   (SELECT round(coalesce(ST_Area(ST_Difference(ST_Transform(p.geom, 32615), ST_Transform(ST_Union(l.g), 32615))), 0)::numeric, 2)
                      FROM l, cartografia.predio p WHERE p.predio_id = @origen GROUP BY p.geom) AS hueco
            """,
            new { lotes = lotes.ToArray(), origen = origen?.Valor },
            ct));
        return origen is null ? (r.Encimados, null, null) : (r.Encimados, r.Dentro, r.Hueco);
    }

    public Task<bool> UltimoResultadoImprocedente(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT coalesce((SELECT NOT procede FROM tramites.visita
                              WHERE tramite_id = @id AND procede IS NOT NULL
                              ORDER BY programada DESC NULLS LAST, visita_id DESC LIMIT 1), false)
            """,
            new { id = tramite.Valor },
            ct));

    public async Task<EstadoVisita> UltimaVisita(TramiteId tramite, CancellationToken ct = default)
    {
        var procede = await Conexion.QueryAsync<bool?>(Cmd(
            // #1055: una visita puede capturarse con fecha pasada; la más reciente es la de fecha mayor.
            "SELECT procede FROM tramites.visita WHERE tramite_id = @id ORDER BY programada DESC NULLS LAST, visita_id DESC LIMIT 1",
            new { id = tramite.Valor },
            ct));
        return procede.ToList() switch
        {
            [] => EstadoVisita.SinVisita,
            [null] => EstadoVisita.Pendiente,
            [false] => EstadoVisita.Improcedente,
            _ => EstadoVisita.Procedente,
        };
    }

    public async Task<(decimal AreaM2, DiferenciaUnion? Diferencia)> DiferenciaConUnion(IReadOnlyList<PredioId> predios, string? geojson, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predios);
        var r = await Conexion.QuerySingleAsync<(decimal Area, decimal Falta, decimal Sobra)>(Cmd(
            $"""
            WITH u AS MATERIALIZED (SELECT ST_Transform(cartografia.union_predios(@ids), 32615) AS g),
                 t AS (SELECT ST_Transform({GeomOrden}, 32615) AS g)
            SELECT round(ST_Area(u.g)::numeric, 2) AS area,
                   round(coalesce(ST_Area(ST_Difference(u.g, t.g)), 0)::numeric, 2) AS falta,
                   round(coalesce(ST_Area(ST_Difference(t.g, u.g)), ST_Area(t.g), 0)::numeric, 2) AS sobra
              FROM u, t
            """,
            new { ids = predios.Select(p => p.Valor).ToArray(), geojson },
            ct));
        return (r.Area, geojson is null ? null : new DiferenciaUnion(r.Falta, r.Sobra));
    }

    public Task GuardarLotes(long ot, PredioId predio, IReadOnlyList<string> lotes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lotes);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.ot_predio
               SET lotes = ARRAY(SELECT ST_SetSRID(ST_GeomFromGeoJSON(x), 4326) FROM unnest(@lotes::text[]) WITH ORDINALITY u(x, i) ORDER BY i)
             WHERE ot_id = @ot AND predio_id = @predio
            """,
            new { lotes = lotes.ToArray(), ot, predio = predio.Valor },
            ct));
    }

    public async Task<IReadOnlyList<int>> OrdenEspiral(IReadOnlyList<string> lotes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lotes);
        // Azimut desde el centro de la manzana (UTM, horario desde el norte); el noroeste (315°) va primero.
        // Con el mismo azimut (lotes alineados), del más cercano al centro al más lejano.
        // ponytail (Rust): solo ordena los lotes nuevos entre sí; los ya numerados de la manzana no se renumeran.
        var orden = await Conexion.QueryAsync<long>(Cmd(
            """
            SELECT l.i
              FROM unnest(@lotes::text[]) WITH ORDINALITY u(x, i)
              CROSS JOIN LATERAL (SELECT u.i, ST_Transform(ST_SetSRID(ST_GeomFromGeoJSON(u.x), 4326), 32615) AS g) l
              LEFT JOIN LATERAL (SELECT ST_Transform(z.geom, 32615) AS geom FROM cartografia.manzana z
                                  WHERE ST_Intersects(z.geom, ST_Transform(ST_PointOnSurface(l.g), 4326)) LIMIT 1) z ON true
              CROSS JOIN LATERAL (SELECT degrees(ST_Azimuth(ST_Centroid(z.geom), ST_Centroid(l.g))) AS az) a
             ORDER BY CASE WHEN a.az >= 315 THEN a.az - 360 ELSE a.az END NULLS LAST,
                      ST_Distance(ST_Centroid(z.geom), ST_Centroid(l.g)), l.i
            """,
            new { lotes = lotes.ToArray() },
            ct));
        return [.. orden.Select(i => (int)i - 1)];
    }

    private sealed record FilaOrdenUbicacion(long ManzanaId, string Zona, string Region, string Manzana, int Siguiente);

    public async Task<UbicacionClave?> UbicacionParaClave(string geojson, CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleOrDefaultAsync<FilaOrdenUbicacion>(Cmd(
            $$"""
            SELECT z.manzana_id, r.zona::text AS zona, r.numero::text AS region, z.numero::text AS manzana,
                   coalesce(max(p.lote::int), 0) + 1 AS siguiente
              FROM cartografia.manzana z
              JOIN cartografia.region r USING (region_id)
              LEFT JOIN cartografia.predio p ON p.manzana_id = z.manzana_id AND p.lote ~ '^\d{3}$'
             WHERE z.geom && {{GeomOrden}} AND ST_CoveredBy({{GeomOrden}}, ST_Buffer(z.geom::geography, 0.01)::geometry)
             GROUP BY z.manzana_id, r.zona, r.numero, z.numero
             LIMIT 1
            """,
            new { geojson },
            ct));
        return r is null ? null : new UbicacionClave(r.ManzanaId, r.Zona, r.Region, r.Manzana, r.Siguiente);
    }

    public async Task<PredioId> NuevoLote(long ot, PredioId madre, string geojson, CancellationToken ct = default)
    {
        var id = await Conexion.ExecuteScalarAsync<long>(Cmd(
            $"""
            INSERT INTO cartografia.predio (tipo_predio, uso, estado_fisico, tipo_suelo, tipo_registro, superficie_m2, colonia_id)
            SELECT tipo_predio, uso, estado_fisico, tipo_suelo, tipo_registro,
                   round(ST_Area(ST_Transform({GeomOrden}, 32615))::numeric, 2), colonia_id
              FROM cartografia.predio WHERE predio_id = @madre
            RETURNING predio_id
            """,
            new { geojson, madre = madre.Valor },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            $"INSERT INTO tramites.ot_predio (ot_id, predio_id, rol, lotes) VALUES (@ot, @id, 'resultado', ARRAY[{GeomOrden}])",
            new { geojson, ot, id },
            ct));
        return new PredioId(id);
    }

    public async Task<string?> ActivarPredio(long ot, TramiteId tramite, PredioId predio, string geojson, UbicacionClave u, char digito, PredioId? copiarDe, string causa, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(u);
        await MarcarOrdenTrabajo(ot, ct);
        // ponytail (Rust): localidad 0001 (cabecera); `cartografia.localidad` aún no tiene geometría.
        var rechazo = await RechazoOrden(() => Conexion.ExecuteAsync(Cmd(
            $"""
            UPDATE cartografia.predio p
               SET geom = ST_Multi({GeomOrden}), manzana_id = @manzana_id, zona = @zona, localidad = '0001', region = @region,
                   manzana = @manzana, lote = @lote, digito_verificador = @digito, estado = 'activo', fecha_alta = catalogo.hoy(),
                   -- #1139: sin superficie declarada vale la del trazo, y queda dicho que no salió de la escritura.
                   superficie_m2 = coalesce(p.superficie_m2, round(ST_Area(ST_Transform({GeomOrden}, 32615))::numeric, 2)),
                   superficie_medida = p.superficie_m2 IS NULL,
                   -- #1173: el número que declaró quien pidió el alta; un lote de subdivisión no trae.
                   numero_postal = coalesce(p.numero_postal, p.numero_exterior_declarado),
                   colonia_id = coalesce((SELECT c.colonia_id FROM cartografia.colonia c
                                           WHERE ST_Covers(c.geom, ST_PointOnSurface({GeomOrden})) LIMIT 1), p.colonia_id),
                   -- RF-EDI-02: el índice da los 10 tramos más cercanos en grados; entre ellos decide la distancia en UTM 15N.
                   tramo_frente_id = (SELECT c.tramo_id FROM (SELECT t.tramo_id, t.geom FROM cartografia.tramo_calle t
                                                               ORDER BY t.geom <-> ST_PointOnSurface({GeomOrden}) LIMIT 10) c
                                       ORDER BY ST_Distance(ST_Transform(c.geom, 32615), ST_Transform(ST_PointOnSurface({GeomOrden}), 32615)) LIMIT 1)
             WHERE p.predio_id = @predio
            """,
            new
            {
                geojson,
                predio = predio.Valor,
                manzana_id = u.ManzanaId,
                zona = u.Zona,
                region = u.Region,
                manzana = u.Manzana,
                lote = u.Lote,
                digito = digito.ToString(),
            },
            ct)));
        if (rechazo is not null)
        {
            return rechazo;
        }
        if (copiarDe is { } madre)
        {
            // Subdivisión: los propietarios de la madre al día de hoy (su vigencia cierra hoy).
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
                SELECT persona_id, @predio, tipo_vinculo, porcentaje, @tramite FROM padron.propietario_predio
                 WHERE predio_id = @madre AND vigencia @> catalogo.hoy()
                """,
                new { predio = predio.Valor, madre = madre.Valor, tramite = tramite.Valor },
                ct));
        }
        else
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
                SELECT titular_id, @predio, 'propietario', 100, tramite_id FROM tramites.tramite WHERE tramite_id = @tramite
                """,
                new { predio = predio.Valor, tramite = tramite.Valor },
                ct));
        }
        await FichaMovimiento(predio, tramite, causa, ct);
        return null;
    }

    public async Task<string?> CambiarGeometriaPredio(long ot, TramiteId tramite, PredioId predio, string geojson, string causa, CancellationToken ct = default)
    {
        await MarcarOrdenTrabajo(ot, ct);
        var rechazo = await RechazoOrden(() => Conexion.ExecuteAsync(Cmd(
            $"""
            -- #702: la superficie de la escritura era la del lote original; ahora vale la del trazo.
            UPDATE cartografia.predio
               SET geom = ST_Multi({GeomOrden}), superficie_m2 = round(ST_Area(ST_Transform({GeomOrden}, 32615))::numeric, 2)
             WHERE predio_id = @predio
            """,
            new { geojson, predio = predio.Valor },
            ct)));
        if (rechazo is not null)
        {
            return rechazo;
        }
        await FichaMovimiento(predio, tramite, causa, ct);
        return null;
    }

    public async Task AplicarZona(TramiteId tramite, PredioId predio, TipoZona zona, string causa, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            "UPDATE cartografia.predio SET tipo_zona = @zona::text::catalogo.tipo_zona WHERE predio_id = @predio",
            new { predio = predio.Valor, zona = EnumBd.Texto(zona) },
            ct));
        await FichaMovimiento(predio, tramite, causa, ct);
    }

    public async Task DarDeBajaPredio(TramiteId tramite, PredioId predio, string causa, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            "UPDATE cartografia.predio SET estado = 'baja' WHERE predio_id = @predio", new { predio = predio.Valor }, ct));
        // Nada se borra (RF-MOV-05): la propiedad vigente cierra hoy, inclusive.
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), greatest(lower(vigencia), catalogo.hoy()), '[]')
             WHERE predio_id = @predio AND upper_inf(vigencia)
            """,
            new { predio = predio.Valor },
            ct));
        await FichaMovimiento(predio, tramite, causa, ct);
    }
}

/// <summary>
/// <c>IRepoPropiedad</c>: plazo de oposición, controversia y cambio de propietario (RF-MOV-02, portado de
/// infra/postgres/propiedad.rs). Lo que el comprador o el propietario no ven por RLS pasa por funciones de 0025.
/// Abrir el plazo está en <c>IRepoAperturaMovimientos.AbrirOposicion</c> (Tramites.cs).
/// </summary>
public sealed partial class PgTx : IRepoPropiedad
{
    private sealed record FilaOrdenCompra(long? PredioId, long? TransmiteId, string? Motivo);

    public async Task<PredioCompra> PredioParaCambio(string clave, string? curpTransmite, CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleAsync<FilaOrdenCompra>(Cmd(
            "SELECT predio_id, transmite_id, motivo FROM tramites.predio_para_cambio(@clave, @curpTransmite)", new { clave, curpTransmite }, ct));
        return r.Motivo is { } m
            ? new PredioCompra.NoSePuede(m)
            : new PredioCompra.Recibida(r.PredioId is { } p ? new PredioId(p) : null, r.TransmiteId is { } q ? new PersonaId(q) : null);
    }

    public Task<bool> EsDeQuienPide(string curpORfc, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM padron.persona pe
                            WHERE pe.persona_id = seguridad.persona_actual() AND (pe.curp = @curpORfc OR pe.rfc = @curpORfc))
            """,
            new { curpORfc },
            ct));

    public Task GuardarDatosCambio(string folio, string clave, MotivoCambio motivo, decimal porcentaje, PersonaId? transmite, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.tramite SET clave_solicitada = @clave, motivo_cambio = @motivo, porcentaje = @porcentaje, transmite_id = @transmite
             WHERE folio = @folio
            """,
            new { folio, clave, motivo = EnumBd.Texto(motivo), porcentaje, transmite = transmite?.Valor },
            ct));

    private sealed record FilaOrdenOposicion(
        DateOnly Plazo,
        bool Vencido,
        int DiasHabiles,
        long? Id,
        string? Por,
        string? Motivo,
        DateTime? OpuestaEn,
        string? AFavor,
        string? MotivoResolucion,
        string? Espera,
        string? EsperaMotivo,
        DateOnly? EsperaHasta);

    public async Task<Oposicion?> OposicionDeTramite(TramiteId tramite, CancellationToken ct = default)
    {
        var filas = (await Conexion.QueryAsync<FilaOrdenOposicion>(Cmd(
            """
            SELECT o.plazo, o.plazo < catalogo.hoy() AS vencido,
                   (SELECT count(*)::int FROM generate_series(catalogo.hoy() + 1, o.plazo, interval '1 day') g(d)
                     WHERE extract(isodow FROM g.d) < 6
                       AND NOT EXISTS (SELECT 1 FROM catalogo.dia_inhabil i WHERE i.fecha = g.d::date)) AS dias_habiles,
                   x.oposicion_id AS id,
                   concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social) AS por,
                   x.motivo, x.opuesta_en, x.a_favor, x.motivo_resolucion, x.espera, x.espera_motivo, x.espera_hasta
              FROM tramites.oposicion o
              LEFT JOIN tramites.oposicion_presentada x USING (tramite_id)
              LEFT JOIN padron.persona pe ON pe.persona_id = x.persona_id
             WHERE o.tramite_id = @tramite
             ORDER BY x.oposicion_id
            """,
            new { tramite = tramite.Valor },
            ct))).ToList();
        return filas is [var o, ..]
            ? new Oposicion(o.Plazo, o.Vencido, o.DiasHabiles, [.. filas.Where(x => x.Id is not null).Select(x => new OposicionPresentada(
                x.Id!.Value, x.Por!, x.Motivo!, Utc(x.OpuestaEn!.Value), x.AFavor is null ? null : EnumBd.Parse<AFavor>(x.AFavor), x.MotivoResolucion,
                (x.Espera, x.EsperaMotivo) is (string tipo, string porque) ? new Espera(tipo, porque, x.EsperaHasta) : null))])
            : null;
    }

    public async Task<Oposicion?> OposicionParaResolver(TramiteId tramite, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            "SELECT 1 FROM tramites.oposicion WHERE tramite_id = @tramite FOR UPDATE", new { tramite = tramite.Valor }, ct));
        return await OposicionDeTramite(tramite, ct);
    }

    public Task<string?> Oponerse(string folio, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT tramites.oponerse(@folio, @motivo)", new { folio, motivo }, ct));

    private sealed record FilaOrdenPendiente(string Folio, string Clave, string Comprador, DateOnly Plazo, bool Opuesta);

    public async Task<IReadOnlyList<OposicionPendiente>> OposicionesPendientes(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaOrdenPendiente>(Cmd(
                "SELECT folio, clave, comprador, plazo, opuesta FROM tramites.oposiciones_pendientes()", null, ct)))
            .Select(o => new OposicionPendiente(o.Folio, o.Clave, o.Comprador, o.Plazo, o.Opuesta))];

    public Task GuardarResolucion(OposicionPresentada oposicion, UsuarioId usuario, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(oposicion);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.oposicion_presentada
               SET a_favor = @aFavor, motivo_resolucion = @motivo, resuelta_por = @usuario, resuelta_en = now()
             WHERE oposicion_id = @id AND a_favor IS NULL
            """,
            new
            {
                id = oposicion.Id,
                aFavor = oposicion.AFavor is { } a ? EnumBd.Texto(a) : null,
                motivo = oposicion.MotivoResolucion,
                usuario = usuario.Valor,
            },
            ct));
    }

    public Task<bool> OtraControversia(TramiteId tramite, PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (
                SELECT 1 FROM tramites.oposicion_presentada x
                  JOIN tramites.tramite t USING (tramite_id)
                  JOIN tramites.tramite_predio tp USING (tramite_id)
                 WHERE tp.predio_id = @predio AND t.tramite_id <> @tramite AND x.a_favor IS NULL
                   AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
            """,
            new { tramite = tramite.Valor, predio = predio.Valor },
            ct));

    public Task CambiarEstadoPredio(PredioId predio, EstadoPredio estado, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE cartografia.predio SET estado = @estado::text::catalogo.estado_predio WHERE predio_id = @predio",
            new { predio = predio.Valor, estado = EnumBd.Texto(estado) },
            ct));

    public async Task<string?> CambiarPropietario(TramiteId tramite, PredioId predio, PersonaId nuevo, string causa, CancellationToken ct = default)
    {
        var activo = await Conexion.QuerySingleOrDefaultAsync<bool?>(Cmd(
            "SELECT estado = 'activo' FROM cartografia.predio WHERE predio_id = @predio FOR UPDATE", new { predio = predio.Valor }, ct));
        if (activo != true)
        {
            return "El predio ya no está activo";
        }
        // Nada se borra: la parte que se transmite termina ayer y el nuevo dueño entra hoy, así la suma de porcentajes
        // nunca pasa de 100 (si entró hoy, su rango queda vacío pero el renglón sigue).
        var (parte, transmite) = await Conexion.QuerySingleAsync<(decimal, long?)>(Cmd(
            "SELECT coalesce(porcentaje, 100), transmite_id FROM tramites.tramite WHERE tramite_id = @id", new { id = tramite.Valor }, ct));
        var args = new { predio = predio.Valor, nuevo = nuevo.Valor, tramite = tramite.Valor, parte, transmite };
        await Conexion.ExecuteAsync(Cmd(
            """
            WITH cerrado AS (
                UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), greatest(lower(vigencia), catalogo.hoy()))
                 WHERE predio_id = @predio AND upper_inf(vigencia) AND (@parte = 100 OR persona_id = @transmite)
                RETURNING persona_id, tipo_vinculo, porcentaje)
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
            SELECT persona_id, @predio, tipo_vinculo, porcentaje - @parte, @tramite FROM cerrado WHERE porcentaje > @parte
            """,
            args,
            ct));
        // Si el nuevo ya era copropietario, su parte se suma en un solo renglón.
        await Conexion.ExecuteAsync(Cmd(
            """
            WITH previa AS (
                UPDATE padron.propietario_predio SET vigencia = daterange(lower(vigencia), greatest(lower(vigencia), catalogo.hoy()))
                 WHERE predio_id = @predio AND persona_id = @nuevo AND upper_inf(vigencia)
                RETURNING porcentaje)
            INSERT INTO padron.propietario_predio (persona_id, predio_id, tipo_vinculo, porcentaje, tramite_id)
            SELECT @nuevo, @predio, (CASE WHEN @parte = 100 THEN 'propietario' ELSE 'copropietario' END)::catalogo.tipo_vinculo,
                   @parte + coalesce((SELECT sum(porcentaje) FROM previa), 0), @tramite
            """,
            args,
            ct));
        await Conexion.ExecuteAsync(Cmd("SELECT padron.quitar_vinculos_de_exduenos(@predio)", args, ct));
        await FichaMovimiento(predio, tramite, causa, ct);
        return null;
    }
}
