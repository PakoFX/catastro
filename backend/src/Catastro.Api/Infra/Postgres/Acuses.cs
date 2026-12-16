using Catastro.Core;
using Catastro.Core.Tramites;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoAcuses</c>: acuse de recibo firmado de una solicitud (RF-TRA-03).</summary>
public sealed partial class PgTx : IRepoAcuses
{
    private sealed record FilaAcuse(string Folio, Guid UuidPublico, string PdfStorageKey);

    private sealed record FilaTrabajoAcuse(bool Terminado, bool ConError);

    public async Task<TrabajoAcuse?> TrabajoAcuse(TramiteId tramite, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaTrabajoAcuse>(Cmd(
            """
            SELECT terminado_en IS NOT NULL AS terminado, ultimo_error IS NOT NULL OR intentos >= max_intentos AS con_error
              FROM auditoria.cola_trabajo
             WHERE tipo = 'emitir_acuse' AND (payload->>'tramite_id')::bigint = @id
             ORDER BY trabajo_id DESC
             LIMIT 1
            """,
            new { id = tramite.Valor },
            ct));
        return f is null ? null : new TrabajoAcuse(f.Terminado, f.ConError);
    }

    public async Task<AcuseTramite?> AcuseDelTramite(TramiteId tramite, CancellationToken ct = default)
    {
        var a = await Conexion.QuerySingleOrDefaultAsync<FilaAcuse>(Cmd(
            """
            SELECT d.folio, d.uuid_publico, d.pdf_storage_key
              FROM tramites.acuse_solicitud a
              JOIN tramites.documento_emitido d USING (documento_emitido_id)
             WHERE a.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));
        return a is null ? null : new AcuseTramite(a.Folio, a.UuidPublico, a.PdfStorageKey);
    }

    private sealed record FilaDatosAcuse(
        long TramiteId,
        string Folio,
        string Tipo,
        DateTime FechaSolicitud,
        DateOnly FechaLimite,
        long? PredioId,
        string? Clave,
        string? Direccion,
        string? Colonia,
        string Titular,
        string Solicitante,
        string? Identificador);

    /// <summary>Lo que imprime el acuse: trámite, plazo, solicitante, titular y predio.</summary>
    public async Task<DatosAcuse?> DatosAcuse(TramiteId tramite, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaDatosAcuse>(Cmd(
            """
            SELECT t.tramite_id, t.folio, t.tipo::text AS tipo, t.fecha_solicitud, t.fecha_limite,
                   tp.predio_id, f.clave_catastral::text AS clave,
                   nullif(concat_ws(' ', f.calle_frente, f.numero_postal), '') AS direccion, f.colonia,
                   -- #636 (RF-VIN-04): «y copropietario(s)», como la ficha del predio.
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno))
                       || CASE WHEN f.titular_id = t.titular_id AND f.copropietarios > 0
                               THEN CASE WHEN f.copropietarios = 1 THEN ' y copropietario' ELSE ' y copropietarios' END
                               ELSE '' END AS titular,
                   coalesce(ps.razon_social, concat_ws(' ', ps.nombres, ps.apellido_paterno, ps.apellido_materno)) AS solicitante,
                   coalesce(ps.curp::text, ps.rfc::text) AS identificador
              FROM tramites.tramite t
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
              JOIN seguridad.usuario su ON su.usuario_id = t.solicitante_id
              JOIN padron.persona ps ON ps.persona_id = su.persona_id
              LEFT JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                  WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
              -- LATERAL + LIMIT: la ficha solo de este predio (con un JOIN normal, RLS recorre todo el padrón).
              LEFT JOIN LATERAL (SELECT v.clave_catastral, v.calle_frente, v.numero_postal, v.colonia, v.titular_id, v.copropietarios
                                   FROM cartografia.v_predio_ficha v WHERE v.predio_id = tp.predio_id LIMIT 1) f ON true
             WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));
        return f is null ? null : new DatosAcuse(
            new TramiteId(f.TramiteId), f.Folio, EnumBd.Parse<TipoTramite>(f.Tipo), Utc(f.FechaSolicitud), f.FechaLimite,
            f.PredioId is { } p ? new PredioId(p) : null, f.Clave, f.Direccion, f.Colonia, f.Titular, f.Solicitante, f.Identificador);
    }

    /// <summary><c>false</c> si el trámite ya tenía acuse (otra corrida ganó): no inserta nada.</summary>
    public async Task<bool> GuardarAcuse(
        TramiteId tramite, PredioId? predio, Guid uuid, string folio, string pdfLlave, byte[] pdfSha256,
        CargaFirmada carga, byte[] firma, short llaveId, UsuarioId firmadoPor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(carga);
        ArgumentNullException.ThrowIfNull(firma);
        // El trámite bloqueado: dos corridas se forman y la segunda ve la primera.
        await Conexion.ExecuteAsync(Cmd(
            "SELECT tramite_id FROM tramites.tramite WHERE tramite_id = @id FOR UPDATE", new { id = tramite.Valor }, ct));
        if (await AcuseDelTramite(tramite, ct) is not null)
        {
            return false;
        }
        var documento = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO tramites.documento_emitido
                (uuid_publico, tipo, folio, tramite_id, predio_id, pdf_storage_key, pdf_sha256, carga_firmada, firma, llave_id, firmado_por)
            VALUES (@uuid, 'acuse', @folio, @tramite, @predio, @pdfLlave, @pdfSha256, @carga::jsonb, @firma, @llaveId, @firmadoPor)
            RETURNING documento_emitido_id
            """,
            new
            {
                uuid,
                folio,
                tramite = tramite.Valor,
                predio = predio?.Valor,
                pdfLlave,
                pdfSha256,
                carga = carga.Json(),
                firma,
                llaveId,
                firmadoPor = firmadoPor.Valor,
            },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO tramites.acuse_solicitud (tramite_id, sello, documento_emitido_id) VALUES (@tramite, @sello, @documento)",
            new { tramite = tramite.Valor, sello = Convert.ToBase64String(firma).TrimEnd('=').Replace('+', '-').Replace('/', '_'), documento },
            ct));
        return true;
    }
}
