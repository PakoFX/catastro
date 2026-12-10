using Catastro.Api.Dominio.Predios;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>Cambio de clasificación de predios: propuesta del Gestor, decisión del Director (0079).</summary>
public sealed partial class PgTx
{
    private sealed record FilaClasificacion(long PropuestaId, Guid UuidPublico, string? ClaveCatastral, string Anterior, string Nueva,
        string Motivo, string Estado, string? MotivoDecision, bool Mia, DateTime PropuestaEn);

    public Task<string?> ClasificacionActual(Guid predio, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT tipo_registro::text FROM cartografia.predio WHERE uuid_publico = @predio AND estado <> 'baja'", new { predio }, ct));

    /// <summary>NULL si el predio ya tiene una propuesta por autorizar.</summary>
    public Task<long?> ProponerClasificacion(Guid predio, string nueva, string motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            INSERT INTO padron.propuesta_clasificacion (predio_id, anterior, nueva, motivo, propuesta_por)
            SELECT p.predio_id, p.tipo_registro, @nueva::catalogo.tipo_registro, @motivo, seguridad.usuario_actual()
              FROM cartografia.predio p
             WHERE p.uuid_publico = @predio AND p.estado <> 'baja'
            ON CONFLICT (predio_id) WHERE estado = 'por_autorizar' DO NOTHING
            RETURNING propuesta_id
            """,
            new { predio, nueva, motivo },
            ct));

    public async Task<IReadOnlyList<PropuestaClasificacion>> PropuestasClasificacion(string? estado, long? id, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaClasificacion>(Cmd(
            """
            SELECT c.propuesta_id, p.uuid_publico, p.clave_catastral::text AS clave_catastral, c.anterior::text AS anterior,
                   c.nueva::text AS nueva, c.motivo, c.estado, c.motivo_decision,
                   c.propuesta_por = seguridad.usuario_actual() AS mia, c.propuesta_en
              FROM padron.propuesta_clasificacion c
              JOIN cartografia.predio p USING (predio_id)
             WHERE (@estado::text IS NULL OR c.estado = @estado) AND (@id::bigint IS NULL OR c.propuesta_id = @id)
             ORDER BY c.propuesta_id DESC
             LIMIT 200
            """,
            new { estado, id },
            ct))).Select(f => new PropuestaClasificacion(f.PropuestaId, f.UuidPublico, f.ClaveCatastral, f.Anterior, f.Nueva, f.Motivo,
                f.Estado, f.MotivoDecision, f.Mia, Utc(f.PropuestaEn)))];

    public Task<string?> DecidirClasificacion(long id, bool aprueba, string? motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT padron.decidir_clasificacion(@id, @aprueba, @motivo)", new { id, aprueba, motivo }, ct));
}
