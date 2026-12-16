using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoTramites</c> sobre la transacción (portado de infra/postgres/tramites.rs). RLS (0010) decide qué
/// trámites ve cada quien: el solicitante los suyos, ventanilla y dirección todos.
/// </summary>
public sealed partial class PgTx : IRepoTramites
{
    private sealed record FilaResumen(
        string Folio,
        string Tipo,
        string Estado,
        DateTime FechaSolicitud,
        DateOnly FechaLimite,
        string Titular,
        Guid? PredioUuid,
        string? Clave,
        string? Direccion,
        string? PredioSituacion,
        string? Asignado,
        int? DiasHabiles,
        string? Devolucion,
        long? OrdenId,
        string? OrdenEstado,
        DateOnly? OposicionHasta,
        bool? Mio,
        int? Corregidos,
        int? DiasTranscurridos,
        int? DocumentoEsperando);

    private static ResumenTramite AResumen(FilaResumen f) => new(
        f.Folio,
        EnumBd.Parse<TipoTramite>(f.Tipo),
        EnumBd.Parse<EstadoTramite>(f.Estado),
        Utc(f.FechaSolicitud),
        f.FechaLimite,
        f.Titular,
        f.PredioUuid,
        f.Clave,
        string.IsNullOrEmpty(f.Direccion) ? null : f.Direccion,
        f.Asignado,
        f.DiasHabiles,
        f.Devolucion,
        f.OrdenId is { } o ? new OrdenDelTramite(o, f.OrdenEstado!, f.OposicionHasta) : null,
        f.Mio,
        f.Corregidos,
        f.DiasTranscurridos,
        f.DocumentoEsperando,
        // #927: la prioridad es para el personal (quien recibe «mio») y solo en casos abiertos.
        f.Mio is not null && f.DiasHabiles is { } restan && f.DiasTranscurridos is { } llevan
            ? Prioridades.De(EnumBd.Parse<TipoTramite>(f.Tipo), restan, llevan, f.DocumentoEsperando)
            : null,
        f.PredioSituacion is null ? null : EnumBd.Parse<SituacionPredio>(f.PredioSituacion));

    /// <remarks>#689: el predio de un alta aún no tiene calle oficial; su dirección es el domicilio que declaró quien la pidió.</remarks>
    private const string ColumnasResumen =
        """
        t.folio, t.tipo::text AS tipo, t.estado::text AS estado, t.fecha_solicitud, t.fecha_limite,
        """ + "\n" + Titular + ",\n" +
        """
        pf.uuid_publico AS predio_uuid,
        """ + PredioGuardado + ", " + AsignadoYPlazo + ", " + Devolucion + ", " + OrdenYMio + ", " + Corregidos + ", " + Antiguedad;

    /// <summary>
    /// #1116: la clave y la dirección del predio. Si quien consulta ya no lo ve (RLS: lo vendió, se dio de baja…), salen
    /// del trámite (<c>tramite_predio</c>, el último dato conocido) y <c>predio_situacion</c> dice por qué.
    /// </summary>
    private const string PredioGuardado =
        """
        coalesce(pf.clave_catastral::text, tp.clave) AS clave,
        coalesce(nullif(concat_ws(' ', pf.calle_frente, pf.numero_postal), ''),
                 (SELECT d.domicilio_declarado FROM cartografia.predio d WHERE d.predio_id = pf.predio_id), tp.direccion) AS direccion,
        CASE WHEN tp.predio_id IS NOT NULL AND pf.predio_id IS NULL
             THEN tramites.situacion_predio(t.tramite_id, tp.predio_id) END AS predio_situacion
        """;

    /// <summary>
    /// #927: días hábiles que lleva abierto el trámite y, para el personal, los que lleva esperando revisión el documento
    /// más viejo (el último archivo de cada requisito en <c>en_revision_manual</c>). Con ellos se calcula la prioridad.
    /// </summary>
    private const string Antiguedad =
        """
        CASE WHEN t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
             THEN -tramites.dias_habiles_hasta((t.fecha_solicitud AT TIME ZONE 'America/Mexico_City')::date) END AS dias_transcurridos,
        CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN (
            SELECT -tramites.dias_habiles_hasta(min((v.subido_en AT TIME ZONE 'America/Mexico_City')::date))
              FROM (SELECT DISTINCT ON (d.tipo_documento_id) d.estado, d.subido_en
                      FROM tramites.documento d WHERE d.tramite_id = t.tramite_id
                     ORDER BY d.tipo_documento_id, d.documento_id DESC) v
             WHERE v.estado = 'en_revision_manual'
        ) END AS documento_esperando
        """;

    /// <summary>
    /// #927: la regla de <see cref="Prioridades.De"/> en SQL, para ordenar la bandeja completa (no solo la página). Usa
    /// las columnas de <see cref="ColumnasResumen"/> y los umbrales de Core como parámetros.
    /// </summary>
    private const string PrioridadSql =
        """
        CASE WHEN x.dias_habiles IS NULL OR x.dias_transcurridos IS NULL THEN 0
             WHEN x.tipo = ANY(@con_plazo) AND x.dias_habiles <= @urgente THEN 2
             WHEN x.tipo = ANY(@con_plazo) AND x.dias_transcurridos * 2 > x.dias_habiles + x.dias_transcurridos THEN 1
             WHEN NOT x.tipo = ANY(@con_plazo) AND x.dias_transcurridos >= @sin_plazo THEN 1
             WHEN coalesce(x.documento_esperando, 0) >= @documento THEN 1
             ELSE 0 END
        """;

    /// <summary>
    /// #858: cuántos requisitos tienen como último archivo uno que corrige a otro rechazado y que nadie ha revisado. Así el
    /// Gestor sabe que el solicitante ya respondió. Lo que espera en «pendiente» no cuenta: todavía no lo envía (#993). Para GES, DIR y ADM.
    /// </summary>
    private const string Corregidos =
        """
        CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN (
            SELECT count(*)::int
              FROM (SELECT DISTINCT ON (d.tipo_documento_id) d.documento_id, d.tipo_documento_id, d.estado
                      FROM tramites.documento d WHERE d.tramite_id = t.tramite_id
                     ORDER BY d.tipo_documento_id, d.documento_id DESC) v
             WHERE v.estado IN ('validando', 'en_revision_manual')
               AND EXISTS (SELECT 1 FROM tramites.documento a
                            WHERE a.tramite_id = t.tramite_id AND a.tipo_documento_id = v.tipo_documento_id
                              AND a.documento_id < v.documento_id AND a.estado = 'rechazado')
        ) END AS corregidos
        """;

    /// <summary>
    /// #636 (RF-VIN-04): el titular del trámite. En la cédula y la constancia de un predio en copropiedad lleva
    /// «y copropietario(s)», como la ficha del predio (<c>pf</c>, de <c>JoinsResumen</c>).
    /// </summary>
    private const string Titular =
        """
        coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno))
            || CASE WHEN t.tipo IN ('cedula', 'no_adeudo') AND pf.titular_id = t.titular_id AND pf.copropietarios > 0
                    THEN CASE WHEN pf.copropietarios = 1 THEN ' y copropietario' ELSE ' y copropietarios' END
                    ELSE '' END AS titular
        """;

    /// <summary>MIG-11 (#310): la orden de trabajo más reciente (de <c>JoinsResumen</c>) y si el caso es de quien consulta.</summary>
    private const string OrdenYMio =
        """
        ow.ot_id AS orden_id, ow.estado AS orden_estado, ow.oposicion_hasta,
        CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN coalesce(t.asignado_a = seguridad.usuario_actual(), false) END AS mio
        """;

    /// <summary>
    /// RF-CAS-04 (#236) y MIG-9 (#308): motivo de la última devolución del Director (cobros, trazo, cédula, constancia o
    /// movimiento) mientras el caso no vuelva a esperarlo (0077). Para GES, DIR y ADM.
    /// </summary>
    private const string Devolucion =
        "CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN tramites.devolucion_pendiente(t.tramite_id) END AS devolucion";

    /// <summary>Quién lleva el caso (para GES, DIR y, desde MIG-17, el ADM) y los días hábiles que le quedan si sigue abierto.</summary>
    private const string AsignadoYPlazo =
        """
        CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM') THEN (
            SELECT nullif(coalesce(pa.razon_social, concat_ws(' ', pa.nombres, pa.apellido_paterno, pa.apellido_materno)), '')
              FROM seguridad.usuario ua JOIN padron.persona pa ON pa.persona_id = ua.persona_id
             WHERE ua.usuario_id = t.asignado_a) END AS asignado,
        CASE WHEN t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
             THEN tramites.dias_habiles_hasta(t.fecha_limite) END AS dias_habiles
        """;

    private const string JoinsResumen =
        """
        FROM tramites.tramite t
        JOIN padron.persona pe ON pe.persona_id = t.titular_id
        LEFT JOIN LATERAL (SELECT predio_id, clave, direccion FROM tramites.tramite_predio
                            WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
        LEFT JOIN cartografia.v_predio_ficha pf ON pf.predio_id = tp.predio_id
        LEFT JOIN LATERAL (SELECT w.ot_id, w.estado::text AS estado,
                                  (SELECT max(o.plazo) FROM tramites.oposicion o
                                    WHERE o.tramite_id = t.tramite_id AND o.plazo >= catalogo.hoy()) AS oposicion_hasta FROM tramites.orden_trabajo w
                            WHERE w.tramite_id = t.tramite_id ORDER BY w.ot_id DESC LIMIT 1) ow
               ON seguridad.rol_actual() IN ('GES', 'DIR', 'ADM')
        """;

    public async Task<(TramiteId Id, string Folio)> CrearTramite(NuevoTramite nuevo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nuevo);
        if (await Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT NOT u.identidad_probada AND r.base IN ('CIU', 'MOR') FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = @u",
            new { u = nuevo.SolicitanteId.Valor },
            ct)))
        {
            throw new Prohibido(IdentidadPrimero.Motivo);
        }
        var (id, folio) = await Conexion.QuerySingleAsync<(long, string)>(Cmd(
            """
            INSERT INTO tramites.tramite (tipo, solicitante_id, titular_id, fecha_limite)
            VALUES (@tipo::text::catalogo.tipo_tramite, @solicitante, @titular, @limite)
            RETURNING tramite_id, folio
            """,
            new { tipo = nuevo.Tipo.Texto(), solicitante = nuevo.SolicitanteId.Valor, titular = nuevo.TitularId.Valor, limite = nuevo.FechaLimite },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO tramites.tramite_predio (tramite_id, predio_id) SELECT @id, unnest(@predios::bigint[])",
            new { id, predios = nuevo.Predios.Select(p => p.Valor).ToArray() },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO tramites.tramite_evento (tramite_id, a_estado, usuario_id) VALUES (@id, 'recibido', @u)",
            new { id, u = nuevo.SolicitanteId.Valor },
            ct));
        var tramite = new TramiteId(id);
        // El predial se abre ya por pagar: le basta el correo de la orden de pago, no dos seguidos.
        if (nuevo.Tipo != TipoTramite.Predial)
        {
            await Encolar(new AvisarTramite(tramite, EstadoTramite.Recibido), null, ct);
        }
        // RF-TRA-03: el acuse no sale aquí sino al dejar «recibido» (GuardarEstadoTramite), con los documentos ya anexados.
        return (tramite, folio);
    }

    private sealed record FilaTramite(
        long TramiteId,
        string Folio,
        string Tipo,
        string Estado,
        long? SolicitanteId,
        long TitularId,
        long? AtendidoPor,
        long? AutorizadoPor,
        DateOnly FechaLimite,
        int Version);

    public Task<Tramite?> TramiteParaActualizar(string folio, CancellationToken ct = default) =>
        LeerTramite(folio, bloquear: true, ct);

    public Task<Tramite?> TramiteParaConsultar(string folio, CancellationToken ct = default) =>
        LeerTramite(folio, bloquear: false, ct);

    private async Task<Tramite?> LeerTramite(string folio, bool bloquear, CancellationToken ct)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaTramite>(Cmd(
            $"""
            SELECT tramite_id, folio, tipo::text AS tipo, estado::text AS estado, solicitante_id, titular_id,
                   atendido_por, autorizado_por, fecha_limite, version
              FROM tramites.tramite WHERE folio = @folio{(bloquear ? " FOR UPDATE" : "")}
            """,
            new { folio },
            ct));
        return f is null ? null : new Tramite
        {
            Id = new TramiteId(f.TramiteId),
            Folio = f.Folio,
            Tipo = EnumBd.Parse<TipoTramite>(f.Tipo),
            Estado = EnumBd.Parse<EstadoTramite>(f.Estado),
            SolicitanteId = f.SolicitanteId is { } solicitante ? new UsuarioId(solicitante) : null,
            TitularId = new PersonaId(f.TitularId),
            AtendidoPor = f.AtendidoPor is { } a ? new UsuarioId(a) : null,
            AutorizadoPor = f.AutorizadoPor is { } z ? new UsuarioId(z) : null,
            FechaLimite = f.FechaLimite,
            Version = f.Version,
        };
    }

    public Task<bool> YaPagado(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM tramites.tramite_evento WHERE tramite_id = @id AND a_estado = 'pagado')",
            new { id = tramite.Valor },
            ct));

    public Task<bool> TramiteExento(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT coalesce(bool_and(p.exento), false)
              FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
             WHERE tp.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));

    public async Task<bool> GuardarEstadoTramite(Tramite tramite, CambioEstado cambio, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tramite);
        ArgumentNullException.ThrowIfNull(cambio);
        bool hecho;
        try
        {
            hecho = await Conexion.ExecuteAsync(Cmd(
                """
                UPDATE tramites.tramite
                   SET estado = @a::text::catalogo.estado_tramite, atendido_por = @atendido, autorizado_por = @autorizado,
                       version = version + 1
                 WHERE tramite_id = @id AND version = @version
                """,
                new
                {
                    id = tramite.Id.Valor,
                    a = cambio.A.Texto(),
                    atendido = tramite.AtendidoPor?.Valor,
                    autorizado = tramite.AutorizadoPor?.Valor,
                    version = tramite.Version,
                },
                ct)) == 1;
        }
        catch (PostgresException e) when (e.SqlState == "P0020")
        {
            // #1049: fn_caso_de_otro: el caso es de otro Gestor y este no revisó documentos en esta revisión.
            throw new Conflicto("Este caso lo lleva otro Gestor; solo quien revisó documentos en esta revisión puede cambiar su estado");
        }
        if (hecho)
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, usuario_id, motivo)
                VALUES (@id, @de::text::catalogo.estado_tramite, @a::text::catalogo.estado_tramite, @u, @motivo)
                """,
                new { id = tramite.Id.Valor, de = cambio.De.Texto(), a = cambio.A.Texto(), u = cambio.UsuarioId?.Valor, motivo = cambio.Motivo },
                ct));
            // RF-TRA-03: el acuse se firma cuando el expediente deja «recibido» (enviado a revisión o completado de oficio).
            // Antes salía al pedir el trámite y siempre decía «Sin anexar». Emitir es idempotente: una vez por trámite.
            if (cambio.De == EstadoTramite.Recibido && cambio.A is not (EstadoTramite.Cancelado or EstadoTramite.Vencido or EstadoTramite.Rechazado) && tramite.Tipo.LlevaAcuse())
            {
                await Encolar(new EmitirAcuse(tramite.Id), null, ct);
            }
            // DIO-5: desde que entra a observaciones corren sus 15 días hábiles para corregir.
            if (cambio.A == EstadoTramite.Observaciones)
            {
                await Encolar(new VencerObservaciones(tramite.Id), null, ct);
            }
            // Lo que el solicitante hizo él mismo (cancelar, corregir) no se le avisa.
            // #770: el «ya puedes descargar» espera al archivo; lo encola quien lo emite.
            if (cambio.A.Avisable() && cambio.UsuarioId != tramite.SolicitanteId
                && !(cambio.A == EstadoTramite.Emitido && tramite.Tipo.AvisaAlTenerArchivo()))
            {
                await Encolar(new AvisarTramite(tramite.Id, cambio.A), null, ct);
            }
        }
        return hecho;
    }

    private sealed record FilaObservaciones(string Folio, DateTime Desde);

    public async Task<(string Folio, DateTimeOffset Desde)?> UltimasObservaciones(TramiteId tramite, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaObservaciones>(Cmd(
            """
            SELECT t.folio, e.creado_en AS desde
              FROM tramites.tramite t
              JOIN LATERAL (SELECT creado_en FROM tramites.tramite_evento
                             WHERE tramite_id = t.tramite_id AND a_estado = 'observaciones'
                             ORDER BY evento_id DESC LIMIT 1) e ON true
             WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));
        return f is null ? null : (f.Folio, Utc(f.Desde));
    }

    public async Task<IReadOnlySet<DateOnly>> DiasInhabiles(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        (await Conexion.QueryAsync<DateOnly>(Cmd(
            "SELECT fecha FROM catalogo.dia_inhabil WHERE fecha BETWEEN @desde AND @hasta", new { desde, hasta }, ct)))
        .ToHashSet();

    public async Task<PredioParaTramite?> PredioParaTramite(Guid uuid, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPredioTramite>(Cmd(
            """
            SELECT predio_id, titular_id FROM cartografia.v_predio_ficha
             WHERE uuid_publico = @uuid AND estado <> 'baja' AND titular_id IS NOT NULL
            """,
            new { uuid },
            ct));
        return f is null ? null : new PredioParaTramite(new PredioId(f.PredioId), new PersonaId(f.TitularId));
    }

    private sealed record FilaPredioTramite(long PredioId, long TitularId);

    public Task<string?> ImpedimentoPredio(Guid uuid, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<string?>(Cmd(
            $"SELECT {ImpedimentoDe("p")} FROM cartografia.predio p WHERE p.uuid_publico = @uuid AND p.estado <> 'baja'", new { uuid }, ct));

    public Task BloquearPredio(string llave, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtext('tramite_predio'), hashtext(@llave))", new { llave }, ct));

    public Task<string?> TramiteAbierto(PredioId predio, TipoTramite tipo, CancellationToken ct = default) =>
        // RLS limita a los trámites que el actor ve; el de un copropietario no choca. Basta para cédula/no adeudo.
        Conexion.QuerySingleOrDefaultAsync<string?>(Cmd(
            """
            SELECT t.folio FROM tramites.tramite t
              JOIN tramites.tramite_predio tp USING (tramite_id)
             WHERE tp.predio_id = @predio AND t.tipo = @tipo::text::catalogo.tipo_tramite
               AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
             LIMIT 1
            """,
            new { predio = predio.Valor, tipo = tipo.Texto() },
            ct));

    public Task<bool> VePrediosDelTramite(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT NOT EXISTS (
              SELECT 1 FROM tramites.tramite_predio tp
               WHERE tp.tramite_id = @id
                 AND NOT EXISTS (SELECT 1 FROM cartografia.v_predio_ficha f WHERE f.predio_id = tp.predio_id AND f.estado <> 'baja'))
            """,
            new { id = tramite.Valor },
            ct));

    public Task<bool> TieneAdeudoPredial(PredioId predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (
                SELECT 1 FROM padron.historial_predial h
                 WHERE h.predio_id = @predio AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo)
            )
            """,
            new { predio = predio.Valor },
            ct));

    public Task<bool> TramiteTieneAdeudo(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (
                SELECT 1 FROM tramites.tramite_predio tp
                  JOIN padron.historial_predial h USING (predio_id)
                 WHERE tp.tramite_id = @tramite AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo)
            )
            """,
            new { tramite = tramite.Valor },
            ct));

    public async Task<Pagina<ResumenTramite>> ListarTramites(FiltroTramites filtro, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        const string donde =
            """
            WHERE (@estado::text IS NULL OR t.estado::text = @estado) AND (@tipo::text IS NULL OR t.tipo::text = @tipo)
              AND (NOT @abiertos OR t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
              AND CASE @caso::text WHEN 'libres' THEN t.asignado_a IS NULL
                                   WHEN 'mios' THEN t.asignado_a = seguridad.usuario_actual()
                                   WHEN 'devueltos' THEN tramites.devolucion_pendiente(t.tramite_id) IS NOT NULL
                                   WHEN 'cobros' THEN EXISTS (SELECT 1 FROM pagos.orden_pago o
                                                               WHERE o.tramite_id = t.tramite_id AND o.estado = 'por_autorizar')
                                   ELSE true END
              AND (@gestor::bigint IS NULL OR t.asignado_a = @gestor)
              AND (@persona::text IS NULL
                   OR t.titular_id IN (SELECT pe.persona_id FROM padron.persona pe WHERE pe.curp = @persona OR pe.rfc = @persona)
                   OR t.solicitante_id IN (SELECT u.usuario_id FROM seguridad.usuario u JOIN padron.persona pe ON pe.persona_id = u.persona_id
                                            WHERE pe.curp = @persona OR pe.rfc = @persona))
            """;
        var p = new
        {
            caso = filtro.Caso,
            gestor = filtro.Gestor,
            persona = filtro.Persona,
            estado = filtro.Estado?.Texto(),
            tipo = filtro.Tipo?.Texto(),
            abiertos = filtro.Abiertos,
            con_plazo = Prioridades.ConPlazoLegal.Select(x => x.Texto()).ToArray(),
            urgente = Prioridades.UrgenteConDiasRestantes,
            sin_plazo = Prioridades.SinPlazoLegalAlta,
            documento = Prioridades.DocumentoEsperandoAlta,
            limite = filtro.Paginacion.Limite,
            desplazamiento = filtro.Paginacion.Desplazamiento,
        };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd($"SELECT count(*) FROM tramites.tramite t {donde}", p, ct));
        var filas = await Conexion.QueryAsync<FilaResumen>(Cmd(
            $"""
            SELECT x.* FROM (
                SELECT {ColumnasResumen}
                {JoinsResumen}
                {donde}
            ) x
            -- #927: la bandeja va por prioridad y, dentro de cada una, el que vence antes; «Mis trámites» y quien
            -- elige «recientes», del más nuevo al más viejo.
            ORDER BY {(filtro.PorPrioridad ? $"{PrioridadSql} DESC, x.fecha_limite, " : "")}x.fecha_solicitud DESC, x.folio DESC
            LIMIT @limite OFFSET @desplazamiento
            """,
            p,
            ct));
        return new Pagina<ResumenTramite>([.. filas.Select(AResumen)], total);
    }

    private sealed record FilaDetalle(
        long TramiteId,
        string Folio,
        string Tipo,
        string Estado,
        DateTime FechaSolicitud,
        DateOnly FechaLimite,
        string? Observaciones,
        string Titular,
        Guid? PredioUuid,
        string? Clave,
        string? Direccion,
        string? PredioSituacion,
        string? Asignado,
        int? DiasHabiles,
        string? Devolucion,
        long? OrdenId,
        string? OrdenEstado,
        DateOnly? OposicionHasta,
        bool? Mio,
        bool EsMio,
        bool Tomado,
        bool ConCobros,
        DateTime Ahora,
        string? Predial,
        bool SinCuenta,
        bool DeOficio,
        int? Corregidos,
        int? DiasTranscurridos,
        int? DocumentoEsperando);

    private sealed record FilaEvento(string? De, string A, string? Motivo, DateTime CreadoEn, string? ActorRol, string? ActorNombre, bool EsSolicitante);

    private sealed record FilaResponsables(string? Gestor, string? Director);

    public async Task<DetalleTramite?> DetalleTramite(string folio, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaDetalle>(Cmd(
            $"""
            SELECT t.tramite_id, t.folio, t.tipo::text AS tipo, t.estado::text AS estado, t.fecha_solicitud,
                   t.fecha_limite, t.observaciones,
                   {Titular},
                   pf.uuid_publico AS predio_uuid,
                   {PredioGuardado},
                   {AsignadoYPlazo}, {Devolucion}, {OrdenYMio},
                   coalesce(t.solicitante_id = seguridad.usuario_actual(), false) AS es_mio, t.asignado_a IS NOT NULL AS tomado,
                   EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.tramite_id = t.tramite_id) AS con_cobros, now() AS ahora,
                   -- DIO-13: predio lleva RLS; si quien consulta no ve alguno (el comprador, por ejemplo), no se dice si debe.
                   CASE WHEN t.tipo NOT IN ('alta', 'predial') THEN (
                       SELECT CASE WHEN count(*) = 0 OR count(pv.predio_id) < count(*) THEN NULL
                                   WHEN bool_or(EXISTS (SELECT 1 FROM padron.historial_predial h
                                                         WHERE h.predio_id = tp.predio_id AND h.saldo > 0
                                                           AND NOT padron.predial_prescrito(h.ejercicio, h.periodo))) THEN 'con_adeudo'
                                   WHEN bool_and(pv.exento) THEN 'exento'
                                   ELSE 'al_corriente' END
                         FROM tramites.tramite_predio tp LEFT JOIN cartografia.predio pv ON pv.predio_id = tp.predio_id
                        WHERE tp.tramite_id = t.tramite_id) END AS predial,
                   t.solicitante_id IS NULL AS sin_cuenta, t.de_oficio, {Corregidos}, {Antiguedad}
            {JoinsResumen}
            WHERE t.folio = @folio
            """,
            new { folio },
            ct));
        if (f is null)
        {
            return null;
        }
        // El trámite ya pasó por el RLS arriba; las funciones de 0051 solo dan nombres al personal (GES, DIR).
        var eventos = (await Conexion.QueryAsync<FilaEvento>(Cmd(
                """
                SELECT e.de_estado::text AS de, e.a_estado::text AS a, e.motivo, e.creado_en,
                       x.rol AS actor_rol, x.nombre AS actor_nombre, coalesce(x.es_solicitante, false) AS es_solicitante
                  FROM tramites.tramite_evento e
                  LEFT JOIN tramites.actores_eventos(@id) x ON x.evento_id = e.evento_id
                 WHERE e.tramite_id = @id
                 ORDER BY e.evento_id
                """,
                new { id = f.TramiteId },
                ct)))
            .Select(e => new EventoHistorial(
                e.De is null ? null : EnumBd.Parse<EstadoTramite>(e.De), EnumBd.Parse<EstadoTramite>(e.A), e.Motivo, Utc(e.CreadoEn),
                new ActorEvento(e.ActorRol is null ? null : EnumBd.Parse<Rol>(e.ActorRol), e.ActorNombre, e.EsSolicitante)))
            .ToList();
        var responsables = await Conexion.QuerySingleOrDefaultAsync<FilaResponsables>(Cmd(
            "SELECT gestor, director FROM tramites.responsables_tramite(@id)", new { id = f.TramiteId }, ct));
        var (requisitos, documentos) = await Expediente(folio, ct);
        var resumen = AResumen(new FilaResumen(
            f.Folio, f.Tipo, f.Estado, f.FechaSolicitud, f.FechaLimite, f.Titular, f.PredioUuid, f.Clave, f.Direccion, f.PredioSituacion, f.Asignado, f.DiasHabiles, f.Devolucion, f.OrdenId, f.OrdenEstado, f.OposicionHasta, f.Mio, f.Corregidos,
            f.DiasTranscurridos, f.DocumentoEsperando));
        // DIO-12: la hora es la de la base, la misma que fecha los eventos.
        var cancelacion = !f.EsMio ? null
            : f.DeOficio ? Cancelacion.EvaluarExento(resumen.Estado)
            : Cancelacion.Evaluar(resumen.Estado, eventos, f.Tomado, f.ConCobros, Utc(f.Ahora));
        var alta = resumen.Tipo == TipoTramite.Alta ? await AltaDeclarada(f.TramiteId, ct) : null;
        return new DetalleTramite(resumen, f.Observaciones, eventos, requisitos, documentos, responsables?.Gestor, responsables?.Director, cancelacion,
            f.Predial is { } predial ? EnumBd.Parse<SituacionPredial>(predial) : null, f.SinCuenta, alta, f.DeOficio);
    }

    // Clase y no record posicional: Dapper no empata el text[] con un constructor.
    private sealed class FilaAltaDeclarada
    {
        public string? Colonia { get; init; }
        public string? Domicilio { get; init; }
        public string? Calle { get; init; }
        public string[] Entre { get; init; } = [];
        public string? TipoPredio { get; init; }
        public decimal? SuperficieM2 { get; init; }
        public string? Terreno { get; init; }
        public bool ConPunto { get; init; }
    }

    /// <summary>#774: lo que se declaró al pedir el alta (el predio en trámite que creó la solicitud).</summary>
    private async Task<AltaDeclarada?> AltaDeclarada(long tramite, CancellationToken ct)
    {
        var a = await Conexion.QuerySingleOrDefaultAsync<FilaAltaDeclarada>(Cmd(
            """
            SELECT c.nombre AS colonia, p.domicilio_declarado AS domicilio, ca.nombre AS calle,
                   coalesce((SELECT array_agg(e.nombre ORDER BY array_position(p.entre_calles_declaradas, e.calle_id))
                               FROM cartografia.calle e WHERE e.calle_id = ANY (p.entre_calles_declaradas)), '{}') AS entre,
                   p.tipo_predio::text AS tipo_predio, CASE WHEN NOT p.superficie_medida THEN p.superficie_m2 END AS superficie_m2, p.terreno_declarado AS terreno,
                   p.punto_referencia IS NOT NULL AS con_punto
              FROM tramites.tramite_predio tp
              JOIN cartografia.predio p USING (predio_id)
              LEFT JOIN cartografia.colonia c ON c.colonia_id = p.colonia_id
              LEFT JOIN cartografia.calle ca ON ca.calle_id = p.calle_declarada_id
             WHERE tp.tramite_id = @tramite
             ORDER BY p.predio_id
             LIMIT 1
            """,
            new { tramite },
            ct));
        return a is null ? null : new AltaDeclarada(a.Colonia, a.Domicilio, a.Calle, a.Entre, a.TipoPredio, a.SuperficieM2?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), a.Terreno, a.ConPunto);
    }
}

/// <summary>
/// Orden de trabajo y plazo de oposición que abre la revisión del expediente (RF-MOV). SQL portado de
/// infra/postgres/{ordenes,propiedad}.rs; el módulo de órdenes reutiliza esto en vez de duplicarlo.
/// </summary>
public sealed partial class PgTx : IRepoAperturaMovimientos
{
    public async Task<long> AbrirOrdenTrabajo(TramiteId tramite, TipoTramite tipo, UsuarioId abiertaPor, CancellationToken ct = default)
    {
        // Baja, cambio de propietario y de zona: nada que trazar; la OT llega directo al Director.
        var id = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO tramites.orden_trabajo (tramite_id, tipo, abierta_por, estado)
            VALUES (@tramite, @tipo::text::catalogo.movimiento, @por,
                    CASE WHEN @tipo IN ('baja', 'cambio_propietario', 'cambio_zona') THEN 'por_autorizar'
                         ELSE 'abierta' END::catalogo.estado_ot)
            RETURNING ot_id
            """,
            new { tramite = tramite.Valor, tipo = tipo.Texto(), por = abiertaPor.Valor },
            ct));
        // Fusión: el lote menor conserva su clave (RF-MOV-03) y se propone la unión como borrador. El trazo viaja con
        // 7 decimales (1 cm): se redondea aquí, porque redondear después podía dejarlo inválido (#700).
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO tramites.ot_predio (ot_id, predio_id, rol)
            SELECT @id, tp.predio_id,
                   CASE WHEN @tipo IN ('subdivision', 'baja', 'cambio_propietario', 'cambio_zona') THEN 'origen'
                        WHEN @tipo = 'fusion' AND row_number() OVER (ORDER BY p.lote, p.predio_id) > 1 THEN 'origen'
                        ELSE 'resultado' END
              FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
             WHERE tp.tramite_id = @tramite
            """,
            new { id, tramite = tramite.Valor, tipo = tipo.Texto() },
            ct));
        if (tipo == TipoTramite.Fusion)
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                UPDATE tramites.ot_predio
                   SET lotes = ARRAY(SELECT (ST_Dump(u)).geom
                                       FROM (SELECT ST_ReducePrecision(cartografia.union_predios(array_agg(x.predio_id)), 0.0000001) AS u
                                               FROM tramites.ot_predio x WHERE x.ot_id = @id) s)
                 WHERE ot_id = @id AND rol = 'resultado'
                """,
                new { id },
                ct));
        }
        return id;
    }

    public Task<long?> OrdenDevuelta(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT max(ot_id) FROM tramites.orden_trabajo WHERE tramite_id = @id AND estado = 'devuelta'",
            new { id = tramite.Valor },
            ct));

    public async Task<bool> CobrosConElDirector(TramiteId tramite, CancellationToken ct = default) =>
        await PropuestaCobro(tramite, bloquear: false, ct) is { Orden.Estado: Catastro.Core.Pagos.EstadoOrdenPago.PorAutorizar };

    public async Task<string?> MotivoNoCambio(TramiteId tramite, CancellationToken ct = default)
    {
        // #1064: dos herederos del mismo predio se forman (la llave de BloquearPredio); si no, los dos verían libre la misma parte.
        await Conexion.ExecuteAsync(Cmd(
            """
            SELECT pg_advisory_xact_lock(hashtext('tramite_predio'), hashtext('predio:' || predio_id))
              FROM tramites.tramite_predio WHERE tramite_id = @id ORDER BY predio_id
            """,
            new { id = tramite.Valor },
            ct));
        return await Conexion.ExecuteScalarAsync<string?>(Cmd("SELECT tramites.motivo_no_cambio(@id)", new { id = tramite.Valor }, ct));
    }

    public Task AbrirOposicion(TramiteId tramite, DateOnly plazo, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "INSERT INTO tramites.oposicion (tramite_id, plazo) VALUES (@tramite, @plazo)", new { tramite = tramite.Valor, plazo }, ct));

    private sealed record FilaAvisoOposicion(string Correo, string Clave, DateOnly Plazo);

    /// <summary>EVE-12: quién se puede oponer y tiene cuenta . Cada uno con la clave y el plazo.</summary>
    public async Task<IReadOnlyList<(Correo Correo, string Clave, DateOnly Plazo)>> AvisosOposicion(TramiteId tramite, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaAvisoOposicion>(Cmd(
            "SELECT correo, clave, plazo FROM tramites.correos_aviso_oposicion(@tramite)", new { tramite = tramite.Valor }, ct)))
            .Select(f => (Correo.Desde(f.Correo), f.Clave, f.Plazo))];
}
