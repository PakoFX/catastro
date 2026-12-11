using Catastro.Core;
using Catastro.Core.Cuentas;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary><c>IRepoSesiones</c> sobre la transacción (portado de infra/postgres/sesiones.rs).</summary>
public sealed partial class PgTx : IRepoSesiones
{
    public Task<Guid> CrearSesion(UsuarioId usuarioId, DateTimeOffset expira, OrigenAcceso? origen = null, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<Guid>(Cmd(
            "INSERT INTO seguridad.sesion (usuario_id, expira, ip, user_agent) VALUES (@u, @expira, @ip::inet, @agente) RETURNING sesion_id",
            new { u = usuarioId.Valor, expira, ip = origen?.Ip?.ToString(), agente = origen?.Agente },
            ct));

    private sealed record FilaSesion(
        Guid SesionId,
        long UsuarioId,
        DateTime UltimoUso,
        DateTime Expira,
        DateTime? MfaEn,
        bool Revocada,
        long PersonaId,
        string Rol);

    public async Task<(Sesion Sesion, Actor Actor)?> BuscarSesion(Guid id, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaSesion>(Cmd(
            """
            SELECT s.sesion_id, s.usuario_id, s.ultimo_uso, s.expira, s.mfa_en,
                   s.revocada_en IS NOT NULL AS revocada, u.persona_id, r.base AS rol
              FROM seguridad.sesion s
              JOIN seguridad.usuario u USING (usuario_id)
              JOIN seguridad.rol r USING (rol_id)
             WHERE s.sesion_id = @id AND u.estado NOT IN ('baja', 'bloqueada')
            """,
            new { id },
            ct));
        if (f is null)
        {
            return null;
        }
        var usuario = new UsuarioId(f.UsuarioId);
        return (
            new Sesion(f.SesionId, usuario, Utc(f.UltimoUso), Utc(f.Expira), f.MfaEn is { } m ? Utc(m) : null, f.Revocada),
            new Actor(usuario, new PersonaId(f.PersonaId), EnumBd.Parse<Rol>(f.Rol)));
    }

    /// <summary>
    /// Renueva la inactividad a lo más una vez por minuto (PAK-8, #265). Antes cada request escribía la fila de la sesión:
    /// con muchas peticiones simultáneas de la misma sesión (teselas del mapa) se formaban en el candado de esa fila.
    /// Si la condición no se cumple, el UPDATE no toca ni bloquea la fila. La sesión puede vencer hasta un minuto antes.
    /// </summary>
    public Task TocarSesion(Guid id, DateTimeOffset ahora, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.sesion SET ultimo_uso = @ahora WHERE sesion_id = @id AND ultimo_uso < @ahora - interval '1 minute'",
            new { id, ahora }, ct));

    public Task ElevarSesion(Guid id, DateTimeOffset ahora, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd("UPDATE seguridad.sesion SET mfa_en = @ahora WHERE sesion_id = @id", new { id, ahora }, ct));

    public Task RevocarSesion(Guid id, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.sesion SET revocada_en = now() WHERE sesion_id = @id AND revocada_en IS NULL", new { id }, ct));

    public Task RevocarSesionesDeUsuario(UsuarioId usuarioId, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE seguridad.sesion SET revocada_en = now() WHERE usuario_id = @u AND revocada_en IS NULL",
            new { u = usuarioId.Valor },
            ct));

    public async Task<IReadOnlyList<Permiso>> Permisos(UsuarioId usuarioId, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<string>(Cmd(
            "SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.usuario u USING (rol_id) WHERE u.usuario_id = @u",
            new { u = usuarioId.Valor },
            ct));
        return [.. filas.Select(Permiso.Parse)];
    }

    /// <summary>Npgsql entrega <c>timestamptz</c> como <see cref="DateTime"/> en UTC.</summary>
    internal static DateTimeOffset Utc(DateTime d) => new(DateTime.SpecifyKind(d, DateTimeKind.Utc));
}
