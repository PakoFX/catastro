using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoDocumentos</c>: expediente de un trámite (portado de infra/postgres/documentos.rs). RLS (0014) decide quién ve y revisa.</summary>
public sealed partial class PgTx : IRepoDocumentos
{
    private sealed record FilaDocumento(long DocumentoId, string Clave, string Estado, string Mime, int Bytes, string? MotivoRechazo, DateTime SubidoEn, bool DeMiIdentidad,
        bool HayAnterior, string? MotivoAnterior, DateTime? AnteriorSubidoEn, string? TomadoDe);

    public async Task<(IReadOnlyList<Requisito> Requisitos, IReadOnlyList<DocumentoExpediente> Vigentes)> Expediente(string folio, CancellationToken ct = default)
    {
        var requisitos = (await Conexion.QueryAsync<Requisito>(Cmd(
            """
            SELECT q.clave, q.nombre, q.obligatorio, q.condicion
              FROM (SELECT DISTINCT ON (d.tipo_documento_id) d.tipo_documento_id, d.clave, d.nombre, x.obligatorio, x.condicion
                      FROM tramites.tramite t
                      JOIN padron.persona pe ON pe.persona_id = t.titular_id
                      LEFT JOIN seguridad.usuario su ON su.usuario_id = t.solicitante_id
                      LEFT JOIN seguridad.rol sr ON sr.rol_id = su.rol_id
                      JOIN LATERAL (
                           SELECT r.tipo_documento_id,
                                  -- RF-MOR-04/05: sobre un predio ajeno la carta poder es obligatoria.
                                  r.obligatorio OR (d0.clave = 'CARTA_PODER' AND coalesce(sr.base IN ('CIU', 'MOR'), false) AND CASE WHEN t.tipo = 'alta' THEN t.titular_id <> su.persona_id
                                       ELSE NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp JOIN tramites.tramite_predio tp USING (predio_id)
                                                         WHERE tp.tramite_id = t.tramite_id AND pp.persona_id = su.persona_id AND upper_inf(pp.vigencia)) END) AS obligatorio,
                                  r.condicion, 1 AS orden
                             FROM tramites.requisito_del_tramite r
                             JOIN catalogo.tipo_documento d0 USING (tipo_documento_id)
                            WHERE r.tramite_id = t.tramite_id
                              -- #989: la carta poder depende de quien tramita (persona moral o notaría), no del titular del predio.
                              AND (r.tipo_persona IS NULL OR r.tipo_persona::text = CASE WHEN d0.clave <> 'CARTA_PODER' THEN pe.tipo_persona::text
                                                                                         WHEN sr.base = 'MOR' THEN 'moral' ELSE 'fisica' END)
                              AND CASE WHEN t.de_oficio THEN 'exento' = ANY (r.motivos)
                                       ELSE r.motivos IS NULL OR coalesce(t.motivo_cambio, 'compra') = ANY (r.motivos) END
                           UNION ALL
                           -- RF-CAS-02: lo que pidió el Gestor es obligatorio.
                           SELECT s.tipo_documento_id, true, s.motivo, 0 FROM tramites.documento_solicitado s WHERE s.tramite_id = t.tramite_id) x ON true
                      JOIN catalogo.tipo_documento d ON d.tipo_documento_id = x.tipo_documento_id
                     WHERE t.folio = @folio
                     ORDER BY d.tipo_documento_id, x.orden) q
             ORDER BY q.obligatorio DESC, q.tipo_documento_id
            """,
            new { folio },
            ct))).ToList();
        var vigentes = (await Conexion.QueryAsync<FilaDocumento>(Cmd(
            """
            SELECT DISTINCT ON (doc.tipo_documento_id)
                   doc.documento_id, td.clave, doc.estado::text AS estado, doc.mime, doc.bytes,
                   doc.motivo_rechazo, doc.subido_en, doc.de_mi_identidad,
                   -- #858: el rechazado que este archivo vino a corregir.
                   ant.documento_id IS NOT NULL AS hay_anterior, ant.motivo_rechazo AS motivo_anterior, ant.subido_en AS anterior_subido_en,
                   -- #918: de qué trámite anterior se tomó (RLS: solo si quien consulta ve ese trámite).
                   (SELECT ot.folio FROM tramites.documento o JOIN tramites.tramite ot ON ot.tramite_id = o.tramite_id
                     WHERE o.documento_id = doc.tomado_de) AS tomado_de
              FROM tramites.documento doc
              JOIN catalogo.tipo_documento td USING (tipo_documento_id)
              JOIN tramites.tramite t ON t.tramite_id = doc.tramite_id
              LEFT JOIN LATERAL (
                   SELECT a.documento_id, a.motivo_rechazo, a.subido_en FROM tramites.documento a
                    WHERE a.tramite_id = doc.tramite_id AND a.tipo_documento_id = doc.tipo_documento_id
                      AND a.documento_id < doc.documento_id AND a.estado = 'rechazado'
                    ORDER BY a.documento_id DESC LIMIT 1) ant ON doc.estado <> 'rechazado'
             WHERE t.folio = @folio
             ORDER BY doc.tipo_documento_id, doc.documento_id DESC
            """,
            new { folio },
            ct)))
            .Select(d => new DocumentoExpediente(
                new DocumentoId(d.DocumentoId), d.Clave, EnumBd.Parse<EstadoDocumento>(d.Estado), d.Mime, d.Bytes, d.MotivoRechazo, Utc(d.SubidoEn), d.DeMiIdentidad,
                d.HayAnterior ? new RechazoAnterior(d.MotivoAnterior, Utc(d.AnteriorSubidoEn!.Value)) : null, d.TomadoDe))
            .ToList();
        return (requisitos, vigentes);
    }

    private sealed record FilaRegistrado(long DocumentoId, DateOnly? FechaVigencia);

    /// <summary>
    /// DIO-5: si el tipo de documento tiene vigencia (<c>catalogo.tipo_documento.vigencia_dias</c>), guarda el último
    /// día válido, contado desde hoy en Coatzacoalcos, y programa su revisión para el día siguiente.
    /// </summary>
    public async Task<DocumentoId> RegistrarDocumento(NuevoDocumento nuevo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nuevo);
        var f = await Conexion.QuerySingleAsync<FilaRegistrado>(Cmd(
            """
            INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, estado, fecha_vigencia)
            SELECT @tramite, tipo_documento_id, @llave, @sha, @mime, @bytes, @estado::text::catalogo.estado_documento,
                   (now() AT TIME ZONE 'America/Mexico_City')::date + vigencia_dias
              FROM catalogo.tipo_documento WHERE clave = @clave
            RETURNING documento_id, fecha_vigencia
            """,
            new
            {
                tramite = nuevo.TramiteId.Valor,
                clave = nuevo.Clave,
                llave = nuevo.StorageKey,
                sha = nuevo.Sha256,
                mime = nuevo.Mime,
                bytes = nuevo.Bytes,
                estado = nuevo.Estado.Texto(),
            },
            ct));
        var id = new DocumentoId(f.DocumentoId);
        if (f.FechaVigencia is { } vigencia)
        {
            await Encolar(new VencerDocumento(id), PlazosExpediente.InicioDelDia(vigencia.AddDays(1)), ct);
        }
        return id;
    }

    public async Task<IReadOnlyList<RequisitoServicio>> RequisitosServicio(TipoTramite tipo, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<RequisitoServicio>(Cmd(
            // Solo lo general: lo que se pide por motivo (exento, herencia…) depende de cada trámite.
            """
            SELECT d.nombre, r.obligatorio, r.condicion, r.tipo_persona::text AS para
              FROM catalogo.requisito_tramite r
              JOIN catalogo.tipo_documento d USING (tipo_documento_id)
             WHERE r.tipo_tramite = @tipo::text::catalogo.tipo_tramite AND r.motivos IS NULL AND NOT d.consulta_sistema
             ORDER BY r.obligatorio DESC, r.tipo_persona NULLS FIRST, d.nombre
            """,
            new { tipo = tipo.Texto() },
            ct))];

    public Task<string?> QuitarDocumento(DocumentoId id, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<string?>(Cmd(
            // La política documento_quitar (RLS) deja borrar solo lo propio en «pendiente» de un trámite en «recibido».
            "DELETE FROM tramites.documento WHERE documento_id = @id AND estado = 'pendiente' RETURNING storage_key",
            new { id = id.Valor },
            ct));

    private sealed record FilaParaVencer(long DocumentoId, long TramiteId, short TipoDocumentoId, string Estado, DateOnly? FechaVigencia, string Folio, string Nombre);

    public async Task<DocumentoParaVencer?> DocumentoParaVencer(DocumentoId id, CancellationToken ct = default)
    {
        var d = await Conexion.QuerySingleOrDefaultAsync<FilaParaVencer>(Cmd(
            """
            SELECT d.documento_id, d.tramite_id, d.tipo_documento_id, d.estado::text AS estado, d.fecha_vigencia, t.folio, td.nombre
              FROM tramites.documento d
              JOIN tramites.tramite t ON t.tramite_id = d.tramite_id
              JOIN catalogo.tipo_documento td ON td.tipo_documento_id = d.tipo_documento_id
             WHERE d.documento_id = @id
               FOR UPDATE OF d
            """,
            new { id = id.Valor },
            ct));
        return d is null ? null : new DocumentoParaVencer(
            new Documento(new DocumentoId(d.DocumentoId), new TramiteId(d.TramiteId), d.TipoDocumentoId, EnumBd.Parse<EstadoDocumento>(d.Estado), d.FechaVigencia),
            d.Folio,
            d.Nombre);
    }

    private sealed record FilaDocumentoActualizar(long DocumentoId, long TramiteId, short TipoDocumentoId, string Estado, DateOnly? FechaVigencia);

    public async Task<Documento?> DocumentoParaActualizar(TramiteId tramite, DocumentoId id, CancellationToken ct = default)
    {
        var d = await Conexion.QuerySingleOrDefaultAsync<FilaDocumentoActualizar>(Cmd(
            """
            SELECT documento_id, tramite_id, tipo_documento_id, estado::text AS estado, fecha_vigencia
              FROM tramites.documento WHERE documento_id = @id AND tramite_id = @tramite FOR UPDATE
            """,
            new { id = id.Valor, tramite = tramite.Valor },
            ct));
        return d is null ? null : new Documento(
            new DocumentoId(d.DocumentoId), new TramiteId(d.TramiteId), d.TipoDocumentoId, EnumBd.Parse<EstadoDocumento>(d.Estado), d.FechaVigencia);
    }

    private sealed record FilaCotejo(string Clave, string Titular);

    public async Task<(string Clave, string Titular)?> DatosCotejo(TramiteId tramite, DocumentoId id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaCotejo>(Cmd(
            """
            SELECT td.clave,
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS titular
              FROM tramites.documento d
              JOIN catalogo.tipo_documento td ON td.tipo_documento_id = d.tipo_documento_id
              JOIN tramites.tramite t ON t.tramite_id = d.tramite_id
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
             WHERE d.documento_id = @id AND d.tramite_id = @tramite
            """,
            new { id = id.Valor, tramite = tramite.Valor },
            ct));
        return f is null ? null : (f.Clave, f.Titular);
    }

    public Task<bool> HayDocumentoPosterior(TramiteId tramite, Documento documento, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(documento);
        return Conexion.ExecuteScalarAsync<bool>(Cmd(
            """
            SELECT EXISTS (SELECT 1 FROM tramites.documento
                            WHERE tramite_id = @tramite AND tipo_documento_id = @tipo AND documento_id > @id)
            """,
            new { tramite = tramite.Valor, tipo = documento.TipoDocumentoId, id = documento.Id.Valor },
            ct));
    }

    public async Task GuardarEstadoDocumento(DocumentoId id, CambioDocumento cambio, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cambio);
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE tramites.documento
               SET estado = @estado::text::catalogo.estado_documento, revisado_por = coalesce(@revisor, revisado_por),
                   motivo_rechazo = @motivo
             WHERE documento_id = @id
            """,
            new { id = id.Valor, estado = cambio.Estado.Texto(), revisor = cambio.RevisadoPor?.Valor, motivo = cambio.MotivoRechazo },
            ct));
        if (cambio.RevisadoPor is { } revisor)
        {
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO tramites.documento_revision (documento_id, revisado_por, resultado, motivo)
                VALUES (@id, @revisor, @estado::text::catalogo.estado_documento, @motivo)
                """,
                new { id = id.Valor, revisor = revisor.Valor, estado = cambio.Estado.Texto(), motivo = cambio.MotivoRechazo },
                ct));
        }
    }

    private sealed record FilaRevision(
        long DocumentoId, string Clave, string Nombre, string Resultado, string? Motivo, string Revisor, DateTime RevisadoEn, DateTime SubidoEn);

    public async Task<IReadOnlyList<DocumentoRevision>?> HistorialRevisiones(string folio, CancellationToken ct = default)
    {
        var existe = await Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT EXISTS (SELECT 1 FROM tramites.tramite WHERE folio = @folio)",
            new { folio },
            ct));
        if (!existe)
        {
            return null;
        }
        var filas = await Conexion.QueryAsync<FilaRevision>(Cmd(
            $"""
            SELECT r.documento_id, td.clave, td.nombre, r.resultado::text AS resultado,
                   r.motivo, {NombreDe("p")} AS revisor, r.creado_en AS revisado_en, d.subido_en
              FROM tramites.documento_revision r
              JOIN tramites.documento d USING (documento_id)
              JOIN tramites.tramite t USING (tramite_id)
              JOIN catalogo.tipo_documento td USING (tipo_documento_id)
              JOIN seguridad.usuario u ON u.usuario_id = r.revisado_por
              JOIN padron.persona p ON p.persona_id = u.persona_id
             WHERE t.folio = @folio
             ORDER BY r.creado_en, r.revision_id
            """,
            new { folio },
            ct));
        return [.. filas.Select(f => new DocumentoRevision(
            new DocumentoId(f.DocumentoId), f.Clave, f.Nombre, EnumBd.Parse<EstadoDocumento>(f.Resultado), f.Motivo,
            f.Revisor, Utc(f.RevisadoEn), Utc(f.SubidoEn)))];
    }

    private sealed record FilaArchivo(string StorageKey, string Mime);

    public async Task<(string Llave, string Mime)?> ArchivoDocumento(string folio, DocumentoId id, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<FilaArchivo>(Cmd(
            """
            SELECT d.storage_key, d.mime FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id)
             WHERE d.documento_id = @id AND t.folio = @folio
            """,
            new { id = id.Valor, folio },
            ct)) is { } f ? (f.StorageKey, f.Mime) : null;
}
