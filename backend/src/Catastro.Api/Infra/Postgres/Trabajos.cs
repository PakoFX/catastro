using Catastro.Core;
using Catastro.Core.Trabajos;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// Administración de la cola sobre la transacción (portado de infra/postgres/trabajos.rs). Se lee de
/// <c>auditoria.v_trabajo</c> (estado derivado, sin payload); se escribe en <c>auditoria.cola_trabajo</c>.
/// </summary>
public sealed partial class PgTx
{
    private sealed record FilaTrabajoCola(
        long TrabajoId, string Tipo, string Estado, short Intentos, short MaxIntentos, DateTime EjecutarEn, DateTime? TerminadoEn,
        string? UltimoError, DateTime? DescartadoEn, string? MotivoDescarte);

    private const string DondeTrabajos = "WHERE (@estado::text IS NULL OR estado = @estado) AND (@tipo::text IS NULL OR tipo = @tipo)";

    /// <summary>Página de trabajos (más recientes primero) y el total que cumple el filtro.</summary>
    public async Task<(IReadOnlyList<ResumenTrabajo> Elementos, long Total)> ListarTrabajos(FiltroTrabajos filtro, Pagina pagina, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var p = new
        {
            estado = filtro.Estado is { } e ? EnumBd.Texto(e) : null,
            tipo = filtro.Tipo,
            limite = pagina.Limite,
            desplazamiento = pagina.Desplazamiento,
        };
        var filas = await Conexion.QueryAsync<FilaTrabajoCola>(Cmd(
            $"""
            SELECT trabajo_id, tipo, estado, intentos, max_intentos, ejecutar_en, terminado_en, ultimo_error, descartado_en, motivo_descarte
              FROM auditoria.v_trabajo {DondeTrabajos}
             ORDER BY trabajo_id DESC LIMIT @limite OFFSET @desplazamiento
            """,
            p,
            ct));
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd($"SELECT count(*) FROM auditoria.v_trabajo {DondeTrabajos}", p, ct));
        return ([.. filas.Select(f => new ResumenTrabajo(
            new TrabajoId(f.TrabajoId), f.Tipo, EnumBd.Parse<EstadoTrabajo>(f.Estado), f.Intentos, f.MaxIntentos, Utc(f.EjecutarEn),
            f.TerminadoEn is { } t ? Utc(t) : null, f.UltimoError, f.DescartadoEn is { } d ? Utc(d) : null, f.MotivoDescarte))], total);
    }

    private sealed record FilaConteoTrabajo(string Estado, long N);

    public async Task<IReadOnlyList<(EstadoTrabajo Estado, long N)>> ContarTrabajos(CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaConteoTrabajo>(Cmd("SELECT estado, count(*) AS n FROM auditoria.v_trabajo GROUP BY estado", null, ct)))
            .Select(f => (EnumBd.Parse<EstadoTrabajo>(f.Estado), f.N))];

    /// <summary>FOR UPDATE sobre la tabla (la vista no se bloquea): el worker no la toma a la vez.</summary>
    public async Task<EstadoTrabajo?> TrabajoParaActualizar(TrabajoId id, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<string?>(Cmd(
            """
            SELECT v.estado FROM auditoria.v_trabajo v
             WHERE v.trabajo_id = (SELECT trabajo_id FROM auditoria.cola_trabajo WHERE trabajo_id = @id FOR UPDATE)
            """,
            new { id = id.Valor },
            ct)) is { } e
            ? EnumBd.Parse<EstadoTrabajo>(e)
            : null;

    public Task AplicarTrabajo(TrabajoId id, AccionTrabajo accion, UsuarioId por, CancellationToken ct = default) => accion switch
    {
        AccionTrabajo.Descartar d => Conexion.ExecuteAsync(Cmd(
            """
            UPDATE auditoria.cola_trabajo
               SET terminado_en = now(), descartado_en = now(), descartado_por = @por, motivo_descarte = @motivo, bloqueado_hasta = NULL
             WHERE trabajo_id = @id
            """,
            new { id = id.Valor, por = por.Valor, motivo = d.Motivo.Trim() },
            ct)),
        _ => Conexion.ExecuteAsync(Cmd(
            "UPDATE auditoria.cola_trabajo SET intentos = 0, ejecutar_en = now(), bloqueado_hasta = NULL WHERE trabajo_id = @id",
            new { id = id.Valor },
            ct)),
    };
}
