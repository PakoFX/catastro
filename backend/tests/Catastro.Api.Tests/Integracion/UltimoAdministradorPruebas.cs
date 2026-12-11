using System.Net;
using System.Net.Http.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #626: siempre queda un Administrador activo. Dos administradores que se quitan el rol el uno al otro al mismo
/// tiempo: uno pasa y el otro da 409. Corre sola porque deja a esos dos como los únicos administradores activos.
/// </summary>
[Trait("Category", "Integracion")]
[Collection(RepartoSinParalelo.Nombre)]
public sealed class UltimoAdministradorPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private static async Task<(long Id, string Cookie)> Administrador()
    {
        var id = (await Escenario.Usuario(Rol.Administrador)).Valor;
        await using var c = Dueno();
        var sesion = await c.ExecuteScalarAsync<Guid>(
            """
            UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = @id;
            INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@id, now() + interval '1 hour', now()) RETURNING sesion_id;
            """,
            new { id });
        return (id, $"{Catastro.Api.Sesiones.Sesion.Cookie}={sesion}");
    }

    private async Task<HttpStatusCode> QuitarRol(string cookie, long a)
    {
        using var http = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var req = new HttpRequestMessage(HttpMethod.Put, new Uri($"/api/v1/usuarios/{a}/rol", UriKind.Relative))
        {
            Content = JsonContent.Create(new { rol = "GES" }),
        };
        req.Headers.Add("Cookie", cookie);
        return (await http.SendAsync(req)).StatusCode;
    }

    [Fact]
    public async Task DosAdministradoresNoSeQuitanElRolAlMismoTiempo()
    {
        var (a, cookieA) = await Administrador();
        var (b, cookieB) = await Administrador();
        await using var c = Dueno();
        // Los demás administradores activos se apartan mientras dura la prueba y se devuelven al final.
        var apartados = (await c.QueryAsync<long>(
            """
            UPDATE seguridad.usuario u SET estado = 'bloqueada' FROM seguridad.rol r
             WHERE r.rol_id = u.rol_id AND r.base = 'ADM' AND u.estado = 'verificada' AND u.usuario_id NOT IN (@a, @b)
            RETURNING u.usuario_id
            """,
            new { a, b })).ToArray();
        try
        {
            var estados = await Task.WhenAll(QuitarRol(cookieA, b), QuitarRol(cookieB, a));
            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], estados.Order());
            Assert.Equal(1L, await c.ExecuteScalarAsync<long>(
                """
                SELECT count(*) FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                 WHERE r.base = 'ADM' AND u.estado = 'verificada'
                """));
        }
        finally
        {
            await c.ExecuteAsync("UPDATE seguridad.usuario SET estado = 'verificada' WHERE usuario_id = ANY(@apartados)", new { apartados });
        }
    }
}
