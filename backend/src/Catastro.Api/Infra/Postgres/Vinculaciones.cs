using Catastro.Api.Dominio.Predios;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>Vinculación que solo coincide por nombre: solicitud del ciudadano y decisión del Gestor (0082).</summary>
public sealed partial class PgTx
{
    private sealed record FilaSolicitudVinculacion(long Id, string Estado, string? Colonia, string TipoPredio, string? TerminaEn,
        DateTime CreadaEn, string? Motivo, Guid? Predio, string? Clave, string? CuentaNombre, string? CuentaCurp, string? CuentaCorreo,
        string? DuenoNombre, string? DuenoCurp);

    public async Task<IReadOnlyList<DuenoPorFolio>> DuenosPorFolio(string folio, CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<DuenoPorFolio>(Cmd(
            "SELECT predio_id, propietario_id, nombre_dueno, nombre_cuenta, persona_cuenta FROM padron.duenos_por_folio(@folio)",
            new { folio },
            ct))];

    /// <summary>NULL si la cuenta ya tiene una solicitud pendiente para ese predio.</summary>
    public Task<long?> CrearSolicitudVinculacion(DuenoPorFolio d, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            INSERT INTO padron.solicitud_vinculacion (usuario_id, persona_id, predio_id, propietario_id)
            VALUES (seguridad.usuario_actual(), @persona, @predio, @propietario)
            ON CONFLICT (usuario_id, predio_id) WHERE estado = 'pendiente' DO NOTHING
            RETURNING solicitud_id
            """,
            new { persona = d.PersonaCuenta, predio = d.PredioId, propietario = d.PropietarioId },
            ct));
    }

    public async Task<IReadOnlyList<SolicitudPorNombre>> SolicitudesVinculacion(string? estado, long? id, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaSolicitudVinculacion>(Cmd(
            "SELECT * FROM padron.solicitudes_vinculacion(@estado, @id)", new { estado, id }, ct)))
            .Select(f => new SolicitudPorNombre(f.Id, f.Estado, f.Colonia, f.TipoPredio, f.TerminaEn, Utc(f.CreadaEn), f.Motivo,
                f.Predio, f.Clave, f.CuentaNombre, f.CuentaCurp, f.CuentaCorreo, f.DuenoNombre, f.DuenoCurp))];

    public Task<string?> DecidirVinculacion(long id, bool aprueba, string? motivo, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<string?>(Cmd(
            "SELECT padron.decidir_vinculacion(@id, @aprueba, @motivo)", new { id, aprueba, motivo }, ct));
}
