using Catastro.Core;
using Catastro.Core.Predios;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoPrediosDeUsuario</c> (#915): los predios de una cuenta y lo que pidió de cada uno, para el Administrador.
/// La RLS del ADM ya deja ver predios, trámites, órdenes, pagos y recibos; aquí solo se filtra por la cuenta elegida.
/// </summary>
public sealed partial class PgTx : IRepoPrediosDeUsuario
{
    /// <summary>La persona de la cuenta y las empresas que representa (persona moral).</summary>
    private const string PersonasDeLaCuenta =
        """
        WITH yo AS (SELECT persona_id FROM seguridad.usuario WHERE usuario_id = @u),
        personas AS (SELECT persona_id FROM yo
                     UNION SELECT m.persona_id FROM padron.persona m JOIN yo ON m.representante_id = yo.persona_id),
        suyos AS (SELECT predio_id FROM padron.propietario_predio
                   WHERE upper_inf(vigencia) AND persona_id IN (SELECT persona_id FROM personas)
                  UNION SELECT predio_id FROM padron.predio_vinculado WHERE persona_id IN (SELECT persona_id FROM personas))
        """;

    public Task<bool> EsCuentaExterna(UsuarioId usuario, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = @u AND r.base IN ('CIU', 'MOR'))",
            new { u = usuario.Valor },
            ct));

    private sealed record FilaPredioDeUsuario(Guid Uuid, string? Clave, string? Colonia, string? Calle, string? Numero, string Relacion,
        decimal? Porcentaje, string? Medio, DateTime? VinculadoEn);

    public async Task<IReadOnlyList<PredioDeUsuario>> PrediosDeUsuario(UsuarioId usuario, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaPredioDeUsuario>(Cmd(
            PersonasDeLaCuenta +
            """
            SELECT f.uuid_publico AS uuid, f.clave_catastral::text AS clave, f.colonia, f.calle_frente AS calle, f.numero_postal AS numero,
                   CASE WHEN f.titular_id IN (SELECT persona_id FROM personas) THEN 'titular'
                        WHEN d.porcentaje IS NOT NULL THEN 'copropietario' ELSE 'vinculado' END AS relacion,
                   d.porcentaje, v.medio, v.vinculado_en
              FROM cartografia.v_predio_ficha f
              LEFT JOIN LATERAL (SELECT sum(pp.porcentaje) AS porcentaje FROM padron.propietario_predio pp
                                  WHERE pp.predio_id = f.predio_id AND upper_inf(pp.vigencia)
                                    AND pp.persona_id IN (SELECT persona_id FROM personas)) d ON true
              LEFT JOIN LATERAL (SELECT pv.medio, pv.vinculado_en FROM padron.predio_vinculado pv
                                  WHERE pv.predio_id = f.predio_id AND pv.persona_id IN (SELECT persona_id FROM personas)
                                  ORDER BY pv.vinculado_en LIMIT 1) v ON true
             WHERE f.predio_id IN (SELECT predio_id FROM suyos)
             ORDER BY f.clave_catastral NULLS LAST, f.uuid_publico
            """,
            new { u = usuario.Valor },
            ct));
        return [.. filas.Select(f => new PredioDeUsuario(f.Uuid, f.Clave, f.Colonia, f.Calle, f.Numero, f.Relacion, f.Porcentaje, f.Medio,
            f.VinculadoEn is { } v ? Utc(v) : null))];
    }

    private sealed record FilaCaja(double? X0, double? Y0, double? X1, double? Y1);

    public async Task<double[]?> CajaPrediosDeUsuario(UsuarioId usuario, CancellationToken ct = default)
    {
        var c = await Conexion.QuerySingleAsync<FilaCaja>(Cmd(
            PersonasDeLaCuenta +
            """
            SELECT ST_XMin(e) AS x0, ST_YMin(e) AS y0, ST_XMax(e) AS x1, ST_YMax(e) AS y1
              FROM (SELECT ST_Extent(p.geom)::geometry AS e FROM cartografia.predio p WHERE p.predio_id IN (SELECT predio_id FROM suyos)) x
            """,
            new { u = usuario.Valor },
            ct));
        return c.X0 is { } x0 ? [x0, c.Y0!.Value, c.X1!.Value, c.Y1!.Value] : null;
    }

    private sealed record FilaTramiteDeUsuario(long Id, string Folio, string Tipo, string Estado, DateTime FechaSolicitud, DateOnly? FechaLimite,
        int? DiasHabiles, string? Gestor);

    private sealed record FilaEventoDeTramite(long TramiteId, DateTime Cuando, string? De, string A, string? Motivo);

    private sealed record FilaOrdenDeTramite(long TramiteId, DateTime Cuando, decimal Monto, string Estado, string? Conceptos);

    private sealed record FilaPagoDeTramite(long TramiteId, DateTime Cuando, decimal Monto, string Medio, string Estado, string? ReciboFolio, Guid? ReciboCodigo);

    private sealed record FilaEmitidoDeTramite(long TramiteId, DateTime Cuando, string Tipo, string Folio, Guid Codigo, string Estado);

    private sealed record FilaEntregadoEnTramite(long TramiteId, string Nombre, string Estado, string? Motivo, DateTime SubidoEn);

    public async Task<ActividadEnPredio?> ActividadEnPredio(UsuarioId usuario, Guid predio, CancellationToken ct = default)
    {
        var predioId = await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT predio_id FROM cartografia.predio WHERE uuid_publico = @predio", new { predio }, ct));
        if (predioId is null)
        {
            return null;
        }
        var args = new { u = usuario.Valor, p = predioId.Value };
        const string Suyos =
            "SELECT t.tramite_id FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id) WHERE t.solicitante_id = @u AND tp.predio_id = @p";
        var tramites = await Conexion.QueryAsync<FilaTramiteDeUsuario>(Cmd(
            $"""
            SELECT t.tramite_id AS id, t.folio, t.tipo::text AS tipo, t.estado::text AS estado, t.fecha_solicitud, t.fecha_limite,
                   CASE WHEN t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado') AND t.fecha_limite IS NOT NULL
                        THEN tramites.dias_habiles_hasta(t.fecha_limite) END AS dias_habiles,
                   (SELECT nullif(coalesce(pa.razon_social, concat_ws(' ', pa.nombres, pa.apellido_paterno, pa.apellido_materno)), '')
                      FROM seguridad.usuario ua JOIN padron.persona pa ON pa.persona_id = ua.persona_id
                     WHERE ua.usuario_id = t.asignado_a) AS gestor
              FROM tramites.tramite t
             WHERE t.tramite_id IN ({Suyos})
             ORDER BY t.fecha_solicitud DESC, t.tramite_id DESC
            """,
            args,
            ct));
        var eventos = await Conexion.QueryAsync<FilaEventoDeTramite>(Cmd(
            $"""
            SELECT e.tramite_id, e.creado_en AS cuando, e.de_estado::text AS de, e.a_estado::text AS a, e.motivo
              FROM tramites.tramite_evento e WHERE e.tramite_id IN ({Suyos}) ORDER BY e.creado_en, e.evento_id
            """,
            args,
            ct));
        var ordenes = await Conexion.QueryAsync<FilaOrdenDeTramite>(Cmd(
            $"""
            SELECT o.tramite_id, o.creado_en AS cuando, o.monto, o.estado::text AS estado,
                   (SELECT string_agg(c.descripcion, ' · ' ORDER BY c.renglon) FROM pagos.orden_pago_concepto c
                     WHERE c.orden_pago_id = o.orden_pago_id) AS conceptos
              FROM pagos.orden_pago o WHERE o.tramite_id IN ({Suyos}) ORDER BY o.creado_en
            """,
            args,
            ct));
        var pagos = await Conexion.QueryAsync<FilaPagoDeTramite>(Cmd(
            $"""
            SELECT o.tramite_id, coalesce(p.completado_en, p.creado_en) AS cuando, p.monto, p.metodo::text AS medio, p.estado::text AS estado,
                   r.folio AS recibo_folio, r.codigo_verificacion AS recibo_codigo
              FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
              LEFT JOIN pagos.recibo_oficial r ON r.pago_id = p.pago_id AND r.cancelado_en IS NULL
             WHERE o.tramite_id IN ({Suyos}) AND p.estado IN ('completed', 'refunded')
             ORDER BY cuando
            """,
            args,
            ct));
        var emitidos = await Conexion.QueryAsync<FilaEmitidoDeTramite>(Cmd(
            $"""
            SELECT d.tramite_id, d.emitido_en AS cuando, d.tipo::text AS tipo, d.folio, d.uuid_publico AS codigo, d.estado::text AS estado
              FROM tramites.documento_emitido d
             WHERE d.tramite_id IN ({Suyos}) AND d.tipo IN ('cedula', 'no_adeudo')
             ORDER BY d.emitido_en
            """,
            args,
            ct));
        var documentos = await Conexion.QueryAsync<FilaEntregadoEnTramite>(Cmd(
            $"""
            SELECT DISTINCT ON (d.tramite_id, d.tipo_documento_id)
                   d.tramite_id, td.nombre, d.estado::text AS estado, d.motivo_rechazo AS motivo, d.subido_en
              FROM tramites.documento d JOIN catalogo.tipo_documento td USING (tipo_documento_id)
             WHERE d.tramite_id IN ({Suyos})
             ORDER BY d.tramite_id, d.tipo_documento_id, d.documento_id DESC
            """,
            args,
            ct));
        return new ActividadEnPredio(
            [.. tramites.Select(t => new TramiteDeUsuario(t.Id, t.Folio, t.Tipo, t.Estado, Utc(t.FechaSolicitud), t.FechaLimite, t.DiasHabiles, t.Gestor))],
            [.. eventos.Select(e => new EventoDeTramite(e.TramiteId, Utc(e.Cuando), e.De, e.A, e.Motivo))],
            [.. ordenes.Select(o => new OrdenDeTramite(o.TramiteId, Utc(o.Cuando), o.Monto, o.Estado, o.Conceptos))],
            [.. pagos.Select(p => new PagoDeTramite(p.TramiteId, Utc(p.Cuando), p.Monto, p.Medio, p.Estado, p.ReciboFolio, p.ReciboCodigo))],
            [.. emitidos.Select(e => new EmitidoDeTramite(e.TramiteId, Utc(e.Cuando), e.Tipo, e.Folio, e.Codigo, e.Estado))],
            [.. documentos.Select(d => new EntregadoEnTramite(d.TramiteId, d.Nombre, d.Estado, d.Motivo, Utc(d.SubidoEn)))]);
    }
}
