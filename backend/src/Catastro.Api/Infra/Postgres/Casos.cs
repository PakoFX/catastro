using Catastro.Api.Dominio.Tramites;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>Casos del Gestor (0040): quién lo lleva, documentos pedidos, visitas, rechazo y devolución.</summary>
public sealed partial class PgTx : IRepoDevolucion
{
    /// <summary>RF-CAS-04 (#234): el Director reabre un documento aprobado al regresar la constancia (0066).</summary>
    public Task<bool> ReabrirDocumento(DocumentoId documento, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT tramites.reabrir_documento(@documento, @motivo)", new { documento = documento.Valor, motivo }, ct));

    /// <summary>MIG-9 (#308): la devolución del Director queda en el historial del caso (0077).</summary>
    public async Task RegistrarDevolucion(string folio, string motivo, CancellationToken ct = default)
    {
        if (!await Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT tramites.registrar_devolucion(@folio, @motivo)", new { folio, motivo }, ct)))
        {
            throw new Conflicto("Solo el Director devuelve un caso, y con motivo");
        }
    }

    public async Task<UsuarioId?> CasoAsignado(TramiteId tramite, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT asignado_a FROM tramites.tramite WHERE tramite_id = @id", new { id = tramite.Valor }, ct)) is { } u ? new UsuarioId(u) : null;

    public Task<string?> NombreAsignado(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            $"""
            SELECT nullif({NombreDe("p")}, '') FROM tramites.tramite t
              JOIN seguridad.usuario u ON u.usuario_id = t.asignado_a
              JOIN padron.persona p ON p.persona_id = u.persona_id
             WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor }, ct));

    private sealed record FilaAvisoCaso(string Folio, string Tipo, bool Recibido, string? Por, string? Lleva, string? Motivo, DateTime CreadoEn, bool DocumentosCorregidos, bool Nuevo, bool SoltarRechazado, bool Urgente, string? Evento, bool Leido);

    /// <summary>
    /// #683: los casos que le dieron o le quitaron al Gestor en los últimos 3 días y siguen así. #916: también los
    /// trámites nuevos, los que llegaron libres en las últimas 24 h y los que el reparto le dio al llegar.
    /// </summary>
    public async Task<IReadOnlyList<AvisoCaso>> AvisosDeMisCasos(UsuarioId yo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaAvisoCaso>(Cmd(
            $"""
            WITH asignaciones AS (
            SELECT t.folio, t.tipo::text AS tipo, m.a = @yo AS recibido, nullif({NombreDe("pp")}, '') AS por, nullif({NombreDe("pl")}, '') AS lleva,
                   m.motivo, m.creado_en, false AS documentos_corregidos,
                   (m.tipo = 'reparto' AND m.a = @yo AND NOT EXISTS (
                        SELECT 1 FROM tramites.caso_movimiento p
                         WHERE p.tramite_id = m.tramite_id AND p.movimiento_id < m.movimiento_id AND p.a IS NOT NULL)) AS nuevo,
                   m.tipo = 'rechazar_soltar' AS soltar_rechazado, false AS urgente, NULL::text AS evento
              FROM tramites.caso_movimiento m
              JOIN tramites.tramite t USING (tramite_id)
              LEFT JOIN seguridad.usuario up ON up.usuario_id = m.por
              LEFT JOIN padron.persona pp ON pp.persona_id = up.persona_id
              LEFT JOIN seguridad.usuario ul ON ul.usuario_id = t.asignado_a
              LEFT JOIN padron.persona pl ON pl.persona_id = ul.persona_id
             WHERE m.tipo IN ('reparto', 'reasignar', 'rechazar_soltar') AND (m.a = @yo OR m.de = @yo) AND m.creado_en > now() - interval '3 days'
               AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
               AND (t.asignado_a IS NOT DISTINCT FROM @yo) = (m.a = @yo)
               AND NOT EXISTS (SELECT 1 FROM tramites.caso_movimiento n
                                WHERE n.tramite_id = m.tramite_id AND n.movimiento_id > m.movimiento_id AND (n.a = @yo OR n.de = @yo))
             ORDER BY m.creado_en DESC LIMIT 10
            ), correcciones AS (
            SELECT t.folio, t.tipo::text AS tipo, true AS recibido, NULL::text AS por, NULL::text AS lleva,
                   NULL::text AS motivo, ultimo.creado_en, true AS documentos_corregidos, false AS nuevo, false AS soltar_rechazado, false AS urgente, NULL::text AS evento
              FROM tramites.tramite t
              JOIN LATERAL (
                   SELECT e.de_estado, e.a_estado, e.creado_en, e.usuario_id
                     FROM tramites.tramite_evento e WHERE e.tramite_id = t.tramite_id
                    ORDER BY e.evento_id DESC LIMIT 1
              ) ultimo ON ultimo.de_estado = 'observaciones' AND ultimo.a_estado = 'en_revision'
                       AND ultimo.usuario_id = t.solicitante_id
             -- #1093: basta con que el solicitante reenvíe; el documento puede seguir validándose o la observación ser de datos.
             WHERE t.asignado_a = @yo AND t.estado = 'en_revision'
             ORDER BY ultimo.creado_en DESC LIMIT 10
            ), libres AS (
            SELECT t.folio, t.tipo::text AS tipo, false AS recibido, NULL::text AS por, NULL::text AS lleva,
                   NULL::text AS motivo, llego.en AS creado_en, false AS documentos_corregidos, true AS nuevo, false AS soltar_rechazado, false AS urgente, NULL::text AS evento
              FROM tramites.tramite t
              JOIN LATERAL (SELECT max(e.creado_en) AS en FROM tramites.tramite_evento e
                             WHERE e.tramite_id = t.tramite_id AND e.a_estado IN ('en_revision', 'pagado')) llego ON true
             WHERE t.asignado_a IS NULL AND NOT t.de_oficio AND t.estado IN ('en_revision', 'pagado')
               AND t.solicitante_id IS DISTINCT FROM @yo AND llego.en > now() - interval '24 hours'
             ORDER BY llego.en DESC LIMIT 10
            ), urgentes AS (
            -- #927: sus casos con plazo legal vencidos o con 3 días hábiles o menos; la fecha es la límite.
            SELECT t.folio, t.tipo::text AS tipo, true AS recibido, NULL::text AS por, NULL::text AS lleva,
                   NULL::text AS motivo, t.fecha_limite::timestamp AS creado_en, false AS documentos_corregidos,
                   false AS nuevo, false AS soltar_rechazado, true AS urgente, NULL::text AS evento
              FROM tramites.tramite t
             WHERE t.asignado_a = @yo AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
               AND t.tipo::text = ANY(@con_plazo) AND tramites.dias_habiles_hasta(t.fecha_limite) <= @urgente
             ORDER BY t.fecha_limite, t.folio LIMIT 10
            ), sucesos AS (
            -- #1093: lo que pasó en sus casos en los últimos 3 días y no hizo él: se pagó, el Director lo devolvió o el
            -- trámite terminó (emitido, rechazado o cancelado; estos llegan ya leídos).
            SELECT t.folio, t.tipo::text AS tipo, true AS recibido, nullif({NombreDe("pe")}, '') AS por, NULL::text AS lleva,
                   e.motivo, e.creado_en, false AS documentos_corregidos, false AS nuevo, false AS soltar_rechazado, false AS urgente,
                   CASE WHEN e.a_estado IN ('emitido', 'rechazado', 'cancelado') THEN e.a_estado::text
                        WHEN e.de_estado = 'por_pagar' THEN 'pagado'
                        ELSE 'devuelto' END AS evento
              FROM tramites.tramite t
              JOIN LATERAL (
                   SELECT x.de_estado, x.a_estado, x.creado_en, x.usuario_id, x.motivo
                     FROM tramites.tramite_evento x WHERE x.tramite_id = t.tramite_id
                    ORDER BY x.evento_id DESC LIMIT 1
              ) e ON (e.de_estado = 'por_pagar' AND e.a_estado = 'pagado')
                  OR (e.de_estado = 'por_autorizar' AND e.a_estado IN ('en_revision', 'pagado'))
                  OR e.a_estado IN ('emitido', 'rechazado', 'cancelado')
              LEFT JOIN seguridad.usuario ue ON ue.usuario_id = e.usuario_id
              LEFT JOIN padron.persona pe ON pe.persona_id = ue.persona_id
             WHERE t.asignado_a = @yo AND e.creado_en > now() - interval '3 days' AND e.usuario_id IS DISTINCT FROM @yo
             ORDER BY e.creado_en DESC LIMIT 10
            ), cobros AS (
            -- #1093: el Director decidió los cobros que propuso; si los devolvió, con su motivo.
            SELECT t.folio, t.tipo::text AS tipo, true AS recibido, nullif({NombreDe("pd")}, '') AS por, NULL::text AS lleva,
                   CASE WHEN o.estado = 'cancelada' THEN o.observaciones END AS motivo, o.decidida_en AS creado_en,
                   false AS documentos_corregidos, false AS nuevo, false AS soltar_rechazado, false AS urgente,
                   CASE WHEN o.estado = 'cancelada' THEN 'cobros_devueltos' ELSE 'cobros_autorizados' END AS evento
              FROM (SELECT DISTINCT ON (tramite_id) * FROM pagos.orden_pago WHERE propuesta_por = @yo ORDER BY tramite_id, orden_pago_id DESC) o
              JOIN tramites.tramite t USING (tramite_id)
              LEFT JOIN seguridad.usuario ud ON ud.usuario_id = o.autorizada_por
              LEFT JOIN padron.persona pd ON pd.persona_id = ud.persona_id
             WHERE o.decidida_en > now() - interval '3 days' AND o.estado IN ('pendiente', 'pagada', 'cancelada')
               AND o.autorizada_por IS DISTINCT FROM @yo
               AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
             ORDER BY o.decidida_en DESC LIMIT 10
            ), oposiciones AS (
            -- #1093: alguien se opuso a un cambio de propietario que lleva.
            SELECT t.folio, t.tipo::text AS tipo, true AS recibido, NULL::text AS por, NULL::text AS lleva, NULL::text AS motivo,
                   op.opuesta_en AS creado_en, false AS documentos_corregidos, false AS nuevo, false AS soltar_rechazado,
                   false AS urgente, 'oposicion' AS evento
              FROM tramites.oposicion_presentada op
              JOIN tramites.tramite t USING (tramite_id)
             WHERE t.asignado_a = @yo AND op.resuelta_en IS NULL AND op.opuesta_en > now() - interval '3 days'
               AND op.registrada_por IS DISTINCT FROM @yo
             ORDER BY op.opuesta_en DESC LIMIT 10
            )
            -- #1051: leído si abrió el trámite después del aviso; el urgente se vuelve a avisar cada día.
            SELECT a.*, a.evento IN ('emitido', 'rechazado', 'cancelado')
                        OR EXISTS (SELECT 1 FROM tramites.aviso_leido l JOIN tramites.tramite lt USING (tramite_id)
                                    WHERE lt.folio = a.folio AND l.usuario_id = @yo
                                      AND l.leido_en >= CASE WHEN a.urgente THEN date_trunc('day', now()) ELSE a.creado_en END) AS leido
              FROM (SELECT * FROM correcciones
                    UNION ALL
                    SELECT * FROM urgentes
                    UNION ALL
                    SELECT * FROM libres
                    UNION ALL
                    SELECT * FROM asignaciones
                    UNION ALL
                    SELECT * FROM sucesos
                    UNION ALL
                    SELECT * FROM cobros
                    UNION ALL
                    SELECT * FROM oposiciones) a
            -- #1120: del más reciente al más viejo (el urgente cuenta como de hoy); lo leído no cambia el orden.
            ORDER BY CASE WHEN a.urgente AND a.evento IS NULL THEN date_trunc('day', now()) ELSE a.creado_en END DESC, a.folio DESC
            """,
            new { yo = yo.Valor, con_plazo = Prioridades.ConPlazoLegal.Select(x => x.Texto()).ToArray(), urgente = Prioridades.UrgenteConDiasRestantes }, ct)))
            .Select(f => new AvisoCaso(f.Folio, EnumBd.Parse<TipoTramite>(f.Tipo), f.Recibido, f.Por, f.Lleva, f.Motivo, Utc(f.CreadoEn), f.DocumentosCorregidos, f.Nuevo, f.SoltarRechazado, f.Urgente, f.Leido, f.Evento))];

    /// <summary>#1051: quien abre el trámite da por leídos sus avisos hasta ahora. <c>false</c> si el folio no existe o no lo ve.</summary>
    /// <summary>
    /// #1051, #1117: da por leídos (o, con <paramref name="leido"/> en falso, por no leídos) los avisos de los trámites que
    /// la persona ve. Leído guarda la hora y el estado del trámite; no leído pone la hora en -infinity, así ningún aviso
    /// cuenta como leído. Devuelve cuántos trámites marcó (RLS: los que no ve no cuentan).
    /// </summary>
    public Task<int> MarcarAvisos(IReadOnlyList<string> folios, bool leido, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.aviso_leido (usuario_id, tramite_id, leido_en, estado)
            SELECT seguridad.usuario_actual(), tramite_id,
                   CASE WHEN @leido THEN now() ELSE '-infinity'::timestamptz END, CASE WHEN @leido THEN estado END
              FROM tramites.tramite WHERE folio = ANY(@folios)
            ON CONFLICT (usuario_id, tramite_id) DO UPDATE SET leido_en = EXCLUDED.leido_en, estado = EXCLUDED.estado
            """,
            new { folios = folios.ToArray(), leido },
            ct));

    /// <summary>#1117: en qué estado leyó cada trámite quien consulta (la campana del ciudadano), del más reciente al más viejo.</summary>
    public async Task<IReadOnlyList<AvisoLeido>> AvisosLeidos(CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<AvisoLeido>(Cmd(
            """
            SELECT t.folio, l.estado::text AS estado
              FROM tramites.aviso_leido l JOIN tramites.tramite t USING (tramite_id)
             WHERE l.usuario_id = seguridad.usuario_actual() AND l.estado IS NOT NULL
             ORDER BY l.leido_en DESC LIMIT 200
            """,
            null,
            ct))];

    private sealed record FilaCasoPorAutorizar(string Folio, string Tipo, string? Gestor, DateTime LlegoEn, bool Leido);

    /// <summary>#1093: los trámites en «por autorizar», del más reciente al más viejo (#1120).</summary>
    public async Task<IReadOnlyList<CasoPorAutorizar>> CasosPorAutorizar(UsuarioId yo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaCasoPorAutorizar>(Cmd(
            $"""
            SELECT t.folio, t.tipo::text AS tipo, nullif({NombreDe("pg")}, '') AS gestor, llego.en AS llego_en,
                   EXISTS (SELECT 1 FROM tramites.aviso_leido l
                            WHERE l.tramite_id = t.tramite_id AND l.usuario_id = @yo AND l.leido_en >= llego.en) AS leido
              FROM tramites.tramite t
              JOIN LATERAL (SELECT max(e.creado_en) AS en FROM tramites.tramite_evento e
                             WHERE e.tramite_id = t.tramite_id AND e.a_estado = 'por_autorizar') llego ON llego.en IS NOT NULL
              LEFT JOIN seguridad.usuario u ON u.usuario_id = t.asignado_a
              LEFT JOIN padron.persona pg ON pg.persona_id = u.persona_id
             WHERE t.estado = 'por_autorizar'
             ORDER BY llego.en DESC, t.folio DESC
             LIMIT 50
            """,
            new { yo = yo.Valor },
            ct)))
            .Select(f => new CasoPorAutorizar(f.Folio, EnumBd.Parse<TipoTramite>(f.Tipo), f.Gestor, Utc(f.LlegoEn), f.Leido))];

    private sealed record FilaCobroPorAutorizar(string Folio, string Tipo, string? Gestor, decimal Monto, DateTime PropuestoEn, bool Leido);

    /// <summary>#1037: las propuestas de cobro que esperan al Director, de la más reciente a la más vieja (#1120).</summary>
    public async Task<IReadOnlyList<CobroPorAutorizar>> CobrosPorAutorizar(UsuarioId yo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaCobroPorAutorizar>(Cmd(
            $"""
            SELECT t.folio, t.tipo::text AS tipo, nullif({NombreDe("pp")}, '') AS gestor, o.monto, o.creado_en AS propuesto_en,
                   EXISTS (SELECT 1 FROM tramites.aviso_leido l
                            WHERE l.tramite_id = t.tramite_id AND l.usuario_id = @yo AND l.leido_en >= o.creado_en) AS leido
              FROM pagos.orden_pago o
              JOIN tramites.tramite t USING (tramite_id)
              LEFT JOIN seguridad.usuario u ON u.usuario_id = o.propuesta_por
              LEFT JOIN padron.persona pp ON pp.persona_id = u.persona_id
             WHERE o.estado = 'por_autorizar'
             ORDER BY o.creado_en DESC, t.folio DESC
             LIMIT 50
            """,
            new { yo = yo.Valor },
            ct)))
            .Select(f => new CobroPorAutorizar(f.Folio, EnumBd.Parse<TipoTramite>(f.Tipo), f.Gestor, f.Monto.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), Utc(f.PropuestoEn), f.Leido))];

    /// <summary>#683: a quién se le manda correo por un movimiento del caso (solo el sistema).</summary>
    public async Task<IReadOnlyList<(string Correo, bool Recibe, string Folio)>> AvisosDeCaso(long movimiento, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<(string, bool, string)>(Cmd(
            "SELECT correo, recibe, folio FROM tramites.avisos_de_caso(@movimiento)", new { movimiento }, ct))];

    public Task AsignarCaso(TramiteId tramite, UsuarioId a, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.tramite SET asignado_a = @a, asignado_en = now() WHERE tramite_id = @id;
            INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, por) VALUES (@id, 'tomar', @a, @a);
            """,
            new { id = tramite.Valor, a = a.Valor },
            ct));

    /// <summary>RF-CAS-01: el Gestor deja libre su caso, con motivo (0054).</summary>
    /// <summary>#926: el Gestor que lleva el caso pide soltarlo (<c>ok</c>, <c>pendiente</c>, <c>cerrado</c>, <c>libre</c>, <c>ajeno</c> o <c>prohibido</c>).</summary>
    public async Task<string> PedirSoltar(TramiteId tramite, string motivo, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<string>(Cmd(
            "SELECT tramites.pedir_soltar(@id, @motivo)", new { id = tramite.Valor, motivo }, ct)) ?? "prohibido";

    /// <summary>#926: el Director decide la solicitud de soltar el caso; con <paramref name="gestor"/> nulo, elige el sistema.</summary>
    public async Task<string> DecidirSoltar(TramiteId tramite, bool aprobar, UsuarioId? gestor, string? motivo, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<string>(Cmd(
            "SELECT tramites.decidir_soltar(@id, @aprobar, @gestor, @motivo)",
            new { id = tramite.Valor, aprobar, gestor = gestor?.Valor, motivo },
            ct)) ?? "prohibido";

    private sealed record FilaSolicitudSoltar(string Folio, string Tipo, long GestorId, string Gestor, int Abiertos, string Motivo, DateTime PedidoEn);

    public async Task<IReadOnlyList<SolicitudSoltarCaso>> SolicitudesSoltar(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaSolicitudSoltar>(Cmd(
            "SELECT folio, tipo, gestor_id, gestor, abiertos, motivo, pedido_en FROM tramites.solicitudes_soltar()", null, ct)))
            .Select(f => new SolicitudSoltarCaso(f.Folio, EnumBd.Parse<TipoTramite>(f.Tipo), f.GestorId, f.Gestor, f.Abiertos, f.Motivo, Utc(f.PedidoEn)))];

    /// <summary>RF-CAS-05 (#917): reparte los casos libres al Gestor que menos ha recibido en el mes (solo el sistema). Devuelve cuántos.</summary>
    public Task<int> RepartirCasos(CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<int>(Cmd("SELECT tramites.repartir_casos()", null, ct));

    /// <summary>
    /// #917: cuántos casos se quedaron sin Gestor tras repartir y a quién avisar (Director y Administrador activos).
    /// Sin correos si no hay casos libres o si el aviso ya salió en las últimas 24 h.
    /// </summary>
    public async Task<(int Libres, IReadOnlyList<string> Correos)> AvisoSinGestores(string asunto, CancellationToken ct = default)
    {
        var libres = await Conexion.ExecuteScalarAsync<int>(Cmd(
            "SELECT count(*)::int FROM tramites.tramite WHERE asignado_a IS NULL AND NOT de_oficio AND estado IN ('en_revision', 'pagado')",
            null,
            ct));
        if (libres == 0)
        {
            return (0, []);
        }
        var correos = await Conexion.QueryAsync<string>(Cmd(
            """
            SELECT u.correo::text FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
             WHERE r.base IN ('DIR', 'ADM') AND u.estado = 'verificada' AND u.eliminada_en IS NULL
               AND NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo q
                                WHERE q.tipo = 'enviar_correo' AND q.payload->>'asunto' = @asunto
                                  AND q.ejecutar_en > now() - interval '24 hours')
             ORDER BY u.usuario_id
            """,
            new { asunto },
            ct));
        return (libres, [.. correos]);
    }

    /// <summary>
    /// MIG-14 (#452): el trámite visible por RLS, sin candado. El Administrador solo lee trámites (no tiene la política de UPDATE);
    /// <c>reasignar_caso</c> bloquea la fila por dentro.
    /// </summary>
    public async Task<TramiteId?> TramiteVisible(string folio, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd("SELECT tramite_id FROM tramites.tramite WHERE folio = @folio", new { folio }, ct)) is { } id
            ? new TramiteId(id)
            : null;

    /// <summary>MIG-12 (#311): estado de la orden de trabajo más reciente del trámite; <c>null</c> = todavía no tiene.</summary>
    public Task<string?> EstadoOrden(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT estado::text FROM tramites.orden_trabajo WHERE tramite_id = @t ORDER BY ot_id DESC LIMIT 1", new { t = tramite.Valor }, ct));

    /// <summary>MIG-12 (#311): lo que el ciudadano declaró que hay en el terreno al pedir el alta (0079); <c>null</c> = nada.</summary>
    public Task<string?> TerrenoDeclarado(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            """
            SELECT p.terreno_declarado FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
             WHERE tp.tramite_id = @t ORDER BY p.predio_id LIMIT 1
            """,
            new { t = tramite.Valor },
            ct));

    /// <summary>RF-CAS-06: <c>ok</c>, o por qué no: <c>prohibido</c>, <c>cerrado</c>, <c>gestor</c>, <c>propio</c> o <c>mismo</c>.</summary>
    public async Task<string> ReasignarCaso(TramiteId tramite, UsuarioId gestor, string motivo, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<string>(Cmd(
            "SELECT tramites.reasignar_caso(@id, @gestor, @motivo)", new { id = tramite.Valor, gestor = gestor.Valor, motivo }, ct)) ?? "prohibido";

    /// <summary>Gestores activos y cuántos casos abiertos lleva cada uno (solo para el Director).</summary>
    public async Task<IReadOnlyList<GestorCaso>> GestoresActivos(string? folio = null, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<GestorCaso>(Cmd(
            """
            SELECT g.usuario_id AS id, g.nombre, g.abiertos, g.recibidos_mes FROM tramites.gestores_activos() g
             WHERE NOT EXISTS (SELECT 1 FROM tramites.tramite t
                                WHERE t.folio = @folio AND g.usuario_id IN (t.asignado_a, t.solicitante_id))
            """,
            new { folio },
            ct))];

    private sealed record FilaCaso(
        long TramiteId, string? AsignadoNombre, long? AsignadoA, string? MotivoCambio, decimal? Porcentaje, string? Transmite, string? ClaveSolicitada, string? CausaBaja,
        bool DatosDePersonal, bool FaltaAceptar, string? Devolucion, string? SoltarGestor, string? SoltarMotivo, DateTime? SoltarPedidoEn);

    private sealed record FilaMovimientoCaso(string Tipo, string? De, string? A, string? Por, string? Motivo, DateTime CreadoEn);

    private sealed record FilaVisita(long VisitaId, DateTime Programada, string? Nota, bool? Procede, string? Resultado, DateTime? RealizadaEn);

    public async Task<CasoTramite?> Caso(string folio, UsuarioId quien, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaCaso>(Cmd(
            $"""
            SELECT t.tramite_id, {NombreDe("p")} AS asignado_nombre, t.asignado_a, t.motivo_cambio, t.porcentaje,
                   {NombreDe("tr")} AS transmite, t.clave_solicitada, t.causa_baja,
                   coalesce(seguridad.rol_actual() IN ('GES', 'DIR', 'ADM'), false) AS datos_de_personal,
                   t.tipo = 'no_adeudo' AND t.estado = 'recibido' AND NOT EXISTS (
                       SELECT 1 FROM tramites.aceptacion a WHERE a.tramite_id = t.tramite_id AND a.aceptada_en IS NOT NULL) AS falta_aceptar,
                   tramites.devolucion_pendiente(t.tramite_id) AS devolucion,
                   CASE WHEN sp.movimiento_id IS NOT NULL THEN {NombreDe("p")} END AS soltar_gestor,
                   sp.motivo AS soltar_motivo, sp.creado_en AS soltar_pedido_en
              FROM tramites.tramite t
              LEFT JOIN tramites.caso_movimiento sp
                     ON seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') AND sp.movimiento_id = tramites.soltar_pendiente(t.tramite_id)
              LEFT JOIN seguridad.usuario u ON u.usuario_id = t.asignado_a
              LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
              LEFT JOIN padron.persona tr ON tr.persona_id = t.transmite_id
             WHERE t.folio = @folio
            """,
            new { folio },
            ct));
        if (f is null)
        {
            return null;
        }
        var visitas = (await Conexion.QueryAsync<FilaVisita>(Cmd(
            "SELECT visita_id, programada, nota, procede, resultado, realizada_en FROM tramites.visita WHERE tramite_id = @id ORDER BY programada DESC NULLS LAST, visita_id DESC",
            new { id = f.TramiteId },
            ct))).Select(v => new VisitaTramite(v.VisitaId, Utc(v.Programada), v.Nota, v.Procede, v.Resultado, v.RealizadaEn is { } r ? Utc(r) : null)).ToList();
        IReadOnlyList<TipoDocumentoCaso> tipos = f.DatosDePersonal
            ? await DocumentosPedibles(new TramiteId(f.TramiteId), ct)
            : [];
        IReadOnlyList<TipoDocumentoCaso> retirables = f.DatosDePersonal
            ? await DocumentosRetirables(new TramiteId(f.TramiteId), ct)
            : [];
        // RLS (0052): solo el personal ve el historial del caso.
        var movimientos = f.DatosDePersonal
            ? (await Conexion.QueryAsync<FilaMovimientoCaso>(Cmd(
                $"""
                SELECT m.tipo, nullif({NombreDe("pd")}, '') AS de, nullif({NombreDe("pa")}, '') AS a, nullif({NombreDe("pp")}, '') AS por,
                       m.motivo, m.creado_en
                  FROM tramites.caso_movimiento m
                  LEFT JOIN seguridad.usuario ud ON ud.usuario_id = m.de
                  LEFT JOIN padron.persona pd ON pd.persona_id = ud.persona_id
                  LEFT JOIN seguridad.usuario ua ON ua.usuario_id = m.a
                  LEFT JOIN padron.persona pa ON pa.persona_id = ua.persona_id
                  LEFT JOIN seguridad.usuario up ON up.usuario_id = m.por
                  LEFT JOIN padron.persona pp ON pp.persona_id = up.persona_id
                 WHERE m.tramite_id = @id
                 ORDER BY m.creado_en, m.movimiento_id
                """,
                new { id = f.TramiteId },
                ct))).Select(m => new MovimientoCaso(m.Tipo, m.De, m.A, m.Por, m.Motivo, Utc(m.CreadoEn))).ToList()
            : null;
        return new CasoTramite(
            f.DatosDePersonal && f.AsignadoA is not null ? f.AsignadoNombre : null,
            f.AsignadoA == quien.Valor,
            f.MotivoCambio,
            f.Porcentaje,
            f.DatosDePersonal && !string.IsNullOrEmpty(f.Transmite) ? f.Transmite : null,
            f.ClaveSolicitada,
            f.CausaBaja,
            f.FaltaAceptar,
            visitas,
            tipos,
            movimientos,
            f.DatosDePersonal ? f.Devolucion : null,
            retirables,
            f.DatosDePersonal && f.SoltarMotivo is not null && f.SoltarPedidoEn is { } pedido
                ? new SoltarPedido(f.SoltarGestor ?? "", f.SoltarMotivo, Utc(pedido))
                : null);
    }

    /// <summary><c>false</c> si el tipo no existe, lo consulta el sistema (DIO-13) o ya se había pedido.</summary>
    /// <summary>
    /// MIG-10 (#309): lo que el Gestor puede pedir en este trámite. Solo los requisitos de su tipo (y del tipo de persona
    /// que lo pidió), sin los que consulta el sistema (DIO-13), sin los ya pedidos y sin los que ya están en el
    /// expediente. Con la orden devuelta (RF-CAS-04) sí se ofrecen los aprobados, para reabrirlos.
    /// </summary>
    public async Task<IReadOnlyList<TipoDocumentoCaso>> DocumentosPedibles(TramiteId tramite, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<TipoDocumentoCaso>(Cmd(
            """
            SELECT d.clave, d.nombre
              FROM tramites.tramite t
              JOIN tramites.requisito_del_tramite r ON r.tramite_id = t.tramite_id
              JOIN catalogo.tipo_documento d ON d.tipo_documento_id = r.tipo_documento_id
              LEFT JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
              LEFT JOIN seguridad.rol ro ON ro.rol_id = u.rol_id
              LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
             WHERE t.tramite_id = @id
               AND NOT d.consulta_sistema
               -- #989: la carta poder es de la cuenta moral; una notaría puede ser persona física.
               AND (p.tipo_persona IS NULL OR (r.tipo_persona IS NULL OR r.tipo_persona::text = CASE WHEN d.clave <> 'CARTA_PODER' THEN p.tipo_persona::text
                                                                                                     WHEN ro.base = 'MOR' THEN 'moral' ELSE 'fisica' END)
                                              AND (d.aplica_a = 'ambas' OR d.aplica_a::text = p.tipo_persona::text))
               AND NOT EXISTS (SELECT 1 FROM tramites.documento_solicitado s
                                WHERE s.tramite_id = t.tramite_id AND s.tipo_documento_id = d.tipo_documento_id)
               AND NOT EXISTS (
                   SELECT 1 FROM tramites.documento x
                    WHERE x.tramite_id = t.tramite_id AND x.tipo_documento_id = d.tipo_documento_id
                      AND x.estado NOT IN ('rechazado', 'vencido')
                      AND NOT EXISTS (SELECT 1 FROM tramites.documento n
                                       WHERE n.tramite_id = x.tramite_id AND n.tipo_documento_id = x.tipo_documento_id
                                         AND n.documento_id > x.documento_id)
                      AND NOT (x.estado IN ('aprobado_automatico', 'aprobado_manual')
                               AND EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                            WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta')))
             ORDER BY d.nombre
            """,
            new { id = tramite.Valor },
            ct))];

    public async Task<bool> PedirDocumento(TramiteId tramite, string clave, string motivo, UsuarioId por, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.documento_solicitado (tramite_id, tipo_documento_id, motivo, pedido_por)
            SELECT @id, tipo_documento_id, @motivo, @por FROM catalogo.tipo_documento WHERE clave = @clave AND NOT consulta_sistema
            ON CONFLICT DO NOTHING
            """,
            new { id = tramite.Valor, clave, motivo, por = por.Valor },
            ct)) == 1;

    /// <summary>
    /// #766: lo que pidió el Gestor y el solicitante todavía no sube (nada de ese tipo desde que se pidió): se puede retirar.
    /// </summary>
    public async Task<IReadOnlyList<TipoDocumentoCaso>> DocumentosRetirables(TramiteId tramite, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<TipoDocumentoCaso>(Cmd(
            $"""
            SELECT d.clave, d.nombre
              FROM tramites.documento_solicitado s
              JOIN catalogo.tipo_documento d USING (tipo_documento_id)
             WHERE s.tramite_id = @id AND {SinEntrega}
             ORDER BY d.nombre
            """,
            new { id = tramite.Valor },
            ct))];

    /// <summary>
    /// #766: borra la petición. <c>sin_peticion</c> si ese documento no se pidió; <c>entregado</c> si ya subieron uno
    /// desde que se pidió; <c>ok</c> si se retiró.
    /// </summary>
    public async Task<string> RetirarPeticion(TramiteId tramite, string clave, CancellationToken ct = default)
    {
        // El trámite ya está bloqueado (TramiteParaActualizar): nadie más sube ni pide mientras tanto.
        var entregado = await Conexion.ExecuteScalarAsync<bool?>(Cmd(
            $"""
            SELECT NOT ({SinEntrega})
              FROM tramites.documento_solicitado s
              JOIN catalogo.tipo_documento d USING (tipo_documento_id)
             WHERE s.tramite_id = @id AND d.clave = @clave
            """,
            new { id = tramite.Valor, clave },
            ct));
        if (entregado is not { } e)
        {
            return "sin_peticion";
        }
        if (e)
        {
            return "entregado";
        }
        await Conexion.ExecuteAsync(Cmd(
            """
            DELETE FROM tramites.documento_solicitado s
             USING catalogo.tipo_documento d
             WHERE d.tipo_documento_id = s.tipo_documento_id AND s.tramite_id = @id AND d.clave = @clave
            """,
            new { id = tramite.Valor, clave },
            ct));
        return "ok";
    }

    /// <summary>
    /// #766: el trámite está en observaciones porque el Gestor pidió un documento (la última vez que entró ahí fue con
    /// «Falta un documento»), no porque algo se rechazó, venció o lo regresó el Director.
    /// </summary>
    public Task<bool> ObservadoPorPeticion(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT coalesce((SELECT e.motivo LIKE 'Falta un documento: %'
                               FROM tramites.tramite_evento e
                              WHERE e.tramite_id = @id AND e.a_estado = 'observaciones'
                              ORDER BY e.evento_id DESC LIMIT 1), false)
            """,
            new { id = tramite.Valor },
            ct));

    private const string SinEntrega = """
        NOT EXISTS (SELECT 1 FROM tramites.documento x
                     WHERE x.tramite_id = s.tramite_id AND x.tipo_documento_id = s.tipo_documento_id
                       AND x.subido_en >= s.pedido_en)
        """;

    /// <summary>#1055: la primera entrada al estado habilita la visita, aunque el Director devuelva el trámite después.</summary>
    public async Task<DateTimeOffset> FechaMinimaVisita(TramiteId tramite, EstadoTramite requerido, CancellationToken ct = default) =>
        Utc(await Conexion.QuerySingleAsync<DateTime>(Cmd(
            """
            -- Al minuto: la pantalla elige horas sin segundos.
            SELECT date_trunc('minute', coalesce((SELECT min(e.creado_en) FROM tramites.tramite_evento e
                              WHERE e.tramite_id = t.tramite_id AND e.a_estado = @estado::catalogo.estado_tramite),
                            t.fecha_solicitud))
              FROM tramites.tramite t WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor, estado = requerido.Texto() }, ct)));

    /// <summary>La visita sin resultado y para cuándo es; <c>null</c> si no hay.</summary>
    public async Task<(long Id, DateTimeOffset Programada)?> VisitaPendiente(TramiteId tramite, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<(long Id, DateTime Programada)?>(Cmd(
            "SELECT visita_id, programada FROM tramites.visita WHERE tramite_id = @id AND procede IS NULL ORDER BY visita_id DESC LIMIT 1",
            new { id = tramite.Valor }, ct)) is { } v ? (v.Id, Utc(v.Programada)) : null;

    /// <summary>#1055: se puede corregir la fecha mientras la visita no tenga resultado.</summary>
    public Task ReprogramarVisita(long visita, DateTimeOffset fecha, string? nota, UsuarioId por, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE tramites.visita SET programada = @fecha, nota = @nota, programada_por = @por WHERE visita_id = @visita AND procede IS NULL",
            new { visita, fecha = fecha.ToUniversalTime(), nota, por = por.Valor }, ct));

    public Task ProgramarVisita(TramiteId tramite, DateTimeOffset fecha, string? nota, UsuarioId por, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "INSERT INTO tramites.visita (tramite_id, programada, nota, programada_por) VALUES (@id, @fecha, @nota, @por)",
            new { id = tramite.Valor, fecha = fecha.ToUniversalTime(), nota, por = por.Valor },
            ct));

    public async Task<bool> RegistrarVisita(TramiteId tramite, long visita, bool procede, string resultado, UsuarioId por, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.visita SET procede = @procede, resultado = @resultado, realizada_por = @por, realizada_en = now()
             WHERE visita_id = @visita AND tramite_id = @id AND procede IS NULL
            """,
            new { id = tramite.Valor, visita, procede, resultado, por = por.Valor },
            ct)) == 1;

    /// <summary>Correo verificado de quien pidió el trámite.</summary>
    public async Task<Correo?> CorreoSolicitante(TramiteId tramite, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<string?>(Cmd(
            """
            SELECT u.correo::text FROM tramites.tramite t JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
             WHERE t.tramite_id = @id AND u.correo_verificado_en IS NOT NULL AND u.estado NOT IN ('baja', 'bloqueada')
            """,
            new { id = tramite.Valor },
            ct)) is { } c ? Correo.Nuevo(c) : null;

    public Task GuardarCausaBaja(string folio, string causa, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("UPDATE tramites.tramite SET causa_baja = @causa WHERE folio = @folio", new { folio, causa }, ct));

    public Task<string?> CausaBaja(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT causa_baja FROM tramites.tramite WHERE tramite_id = @id", new { id = tramite.Valor }, ct));

    public Task<string?> OponerseEnVentanilla(string folio, string identificador, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT tramites.oponerse_en_ventanilla(@folio, @identificador, @motivo)", new { folio, identificador, motivo }, ct));

    public async Task<bool> PonerEnEspera(long oposicion, string espera, string motivo, DateOnly? hasta, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.oposicion_presentada SET espera = @espera, espera_motivo = @motivo, espera_hasta = @hasta
             WHERE oposicion_id = @id AND a_favor IS NULL
            """,
            new { id = oposicion, espera, motivo, hasta },
            ct)) == 1;

    /// <summary>
    /// RF-MOV-08: bloques de superficie que faltan por cobrar (tarifa por bloque y cuántos). <paramref name="soloPagado"/> cuenta
    /// solo lo ya pagado; si no, también lo propuesto. Se tolera 1 m² de proyección. <c>null</c> si no falta nada.
    /// </summary>
    public async Task<RenglonCobro?> DiferenciaPorSuperficie(TramiteId tramite, decimal areaM2, bool soloPagado, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<(long TarifaId, int Faltan)?>(Cmd(
            """
            WITH v AS (SELECT * FROM catalogo.tarifa
                        WHERE tipo_tramite = (SELECT tipo FROM tramites.tramite WHERE tramite_id = @id)
                          AND vigencia @> (now() AT TIME ZONE 'America/Mexico_City')::date),
                 bloque AS (SELECT tarifa_id, bloque_m2 FROM v WHERE bloque_m2 IS NOT NULL ORDER BY tarifa_id DESC LIMIT 1),
                 cobrado AS (SELECT coalesce(sum(round(c.monto / nullif(t.monto, 0))), 0) AS bloques
                               FROM pagos.orden_pago o JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
                               JOIN catalogo.tarifa t ON t.tarifa_id = c.tarifa_id AND t.bloque_m2 IS NOT NULL
                              WHERE o.tramite_id = @id AND (o.estado = 'pagada' OR (NOT @soloPagado AND o.estado IN ('pendiente', 'por_autorizar'))))
            SELECT b.tarifa_id, (ceil(greatest(@area - 1 - (SELECT max(base_m2) FROM v), 0) / b.bloque_m2) - c.bloques)::int
              FROM bloque b, cobrado c WHERE EXISTS (SELECT 1 FROM v WHERE base_m2 IS NOT NULL)
            """,
            new { id = tramite.Valor, area = areaM2, soloPagado },
            ct));
        return f is { } x && x.Faltan > 0 ? new RenglonCobro(x.TarifaId, x.Faltan) : null;
    }

    /// <summary>Marca por devolver los cobros completados del trámite y los encola.</summary>
    public async Task PedirDevolucion(TramiteId tramite, UsuarioId por, string motivo, CancellationToken ct = default)
    {
        var pagos = await Conexion.QueryAsync<long>(Cmd(
            """
            UPDATE pagos.pago p SET devolucion_pedida_en = now(), devolucion_por = @por, devolucion_motivo = @motivo
              FROM pagos.orden_pago o
             WHERE o.orden_pago_id = p.orden_pago_id AND o.tramite_id = @id AND p.estado = 'completed'
               AND p.devolucion_pedida_en IS NULL AND p.resuelto_en IS NULL
            RETURNING p.pago_id
            """,
            new { id = tramite.Valor, por = por.Valor, motivo },
            ct));
        foreach (var p in pagos)
        {
            await Encolar(new Core.Puertos.DevolverCargo(new PagoId(p)), null, ct);
        }
    }

    /// <summary>Lo que falta por devolver de un pago: su cargo y método, si sigue completado y se pidió.</summary>
    public async Task<(string OpenpayId, MetodoPago Metodo)?> PagoPorDevolver(PagoId pago, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<(string OpenpayId, string Metodo)?>(Cmd(
            "SELECT openpay_id, metodo::text FROM pagos.pago WHERE pago_id = @id AND estado = 'completed' AND devolucion_pedida_en IS NOT NULL AND resuelto_en IS NULL",
            new { id = pago.Valor },
            ct)) is { } f ? (f.OpenpayId, EnumBd.Parse<MetodoPago>(f.Metodo)) : null;

    /// <summary>Openpay confirmó la devolución: el pago queda devuelto, su recibo cancelado y su documento también.</summary>
    public async Task RegistrarDevolucion(PagoId pago, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            "UPDATE pagos.pago SET estado = 'refunded' WHERE pago_id = @id AND estado = 'completed'", new { id = pago.Valor }, ct));
        await Conexion.ExecuteAsync(Cmd(
            """
            WITH r AS (UPDATE pagos.recibo_oficial r
                          SET cancelado_en = now(), cancelado_por = p.devolucion_por, motivo_cancelacion = 'Pago devuelto: ' || p.devolucion_motivo
                         FROM pagos.pago p WHERE p.pago_id = r.pago_id AND p.pago_id = @id AND r.cancelado_en IS NULL
                       RETURNING r.documento_emitido_id, r.motivo_cancelacion)
            UPDATE tramites.documento_emitido d SET estado = 'cancelado', cancelado_en = now(), motivo_cancelacion = r.motivo_cancelacion
              FROM r WHERE d.documento_emitido_id = r.documento_emitido_id AND d.estado = 'vigente'
            """,
            new { id = pago.Valor },
            ct));
    }

    public Task<bool> FaltaAceptar(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT tipo = 'no_adeudo' AND estado = 'recibido'
                   AND NOT EXISTS (SELECT 1 FROM tramites.aceptacion a WHERE a.tramite_id = t.tramite_id AND a.aceptada_en IS NOT NULL)
              FROM tramites.tramite t WHERE tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));

    /// <summary><c>false</c> si ya aceptó o agotó los envíos.</summary>
    public async Task<bool> FijarCodigoAceptacion(TramiteId tramite, byte[] huella, DateTimeOffset vence, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.aceptacion AS a (tramite_id, codigo_hash, vence, envios) VALUES (@id, @huella, @vence, 1)
            ON CONFLICT (tramite_id) DO UPDATE SET codigo_hash = excluded.codigo_hash, vence = excluded.vence, envios = a.envios + 1
             WHERE a.aceptada_en IS NULL AND a.envios < 3 AND a.intentos < 5
            """,
            new { id = tramite.Valor, huella, vence },
            ct)) == 1;

    /// <summary>#676: dice si hay un código sin usar que se mandó después de <paramref name="desde"/> (se manda con <c>vence = envío + vigencia</c>).</summary>
    public Task<bool> CodigoAceptacionVigenteDesde(TramiteId tramite, DateTimeOffset desde, TimeSpan vigencia, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM tramites.aceptacion WHERE tramite_id = @id AND aceptada_en IS NULL AND vence > @limite)",
            new { id = tramite.Valor, limite = (desde + vigencia).ToUniversalTime() },
            ct));

    /// <summary>Cuenta el intento y dice si el código era el bueno y seguía vivo.</summary>
    public Task<bool> UsarCodigoAceptacion(TramiteId tramite, byte[] huella, DateTimeOffset ahora, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            UPDATE tramites.aceptacion
               SET intentos = intentos + 1, aceptada_en = CASE WHEN codigo_hash = @huella AND vence > @ahora THEN @ahora END
             WHERE tramite_id = @id AND aceptada_en IS NULL AND intentos < 5
            RETURNING aceptada_en IS NOT NULL
            """,
            new { id = tramite.Valor, huella, ahora = ahora.ToUniversalTime() },
            ct));
}
