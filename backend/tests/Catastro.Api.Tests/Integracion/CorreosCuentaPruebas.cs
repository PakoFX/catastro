using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// #598: el Administrador ve qué correos se le mandaron a una cuenta (verificación, intentos de registro con su correo,
/// recuperación…) y en qué quedaron sus enlaces, sin ver nunca el cuerpo, los enlaces ni los códigos.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class CorreosCuentaPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private static async Task<(long Id, string Correo)> CrearUsuario(Rol rol)
    {
        var id = await Escenario.Usuario(rol);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        await using var c = Dueno();
        var correo = await c.QuerySingleAsync<string>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = 'verificada' WHERE usuario_id = @id RETURNING correo::text",
            new { hash, id = id.Valor });
        return (id.Valor, correo);
    }

    private static async Task<string> Sesion(long usuario)
    {
        await using var c = Dueno();
        var id = await c.ExecuteScalarAsync<Guid>(
            "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@usuario, now() + interval '1 hour', now()) RETURNING sesion_id",
            new { usuario });
        return $"{Catastro.Api.Sesiones.Sesion.Cookie}={id}";
    }

    private async Task<(HttpStatusCode Estado, string Texto)> Pedir(string metodo, string ruta, string? cookie, object? cuerpo = null)
    {
        using var http = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var req = new HttpRequestMessage(new HttpMethod(metodo), new Uri(ruta, UriKind.Relative))
        {
            Content = cuerpo is null ? null : JsonContent.Create(cuerpo),
        };
        if (cookie is not null)
        {
            req.Headers.Add("Cookie", cookie);
        }
        var r = await http.SendAsync(req);
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ElAdministradorVeLosCorreosYEnlacesDeLaCuentaSinElContenido()
    {
        var (admId, _) = await CrearUsuario(Rol.Administrador);
        var adm = await Sesion(admId);
        var (id, correo) = await CrearUsuario(Rol.Ciudadano);

        // Alguien intenta registrarse con su correo y luego la persona pide recuperar su contraseña.
        var (registro, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "otra",
            primer_apellido = "persona",
            curp = Escenario.CurpUnica().Valor,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, registro);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo })).Estado);

        var (estado, texto) = await Pedir("GET", $"/api/v1/usuarios/{id}/correos", adm);
        Assert.Equal(HttpStatusCode.OK, estado);
        var cuerpo = JsonElement.Parse(texto);
        var correos = cuerpo.GetProperty("correos").EnumerateArray().ToList();
        Assert.Equal(["acceso", "intento_registro"], correos.Select(c => c.GetProperty("tipo").GetString()!));
        Assert.Contains("Ya tienes una cuenta", correos[1].GetProperty("asunto").GetString(), StringComparison.Ordinal);
        Assert.All(correos, c => Assert.Equal("pendiente", c.GetProperty("estado").GetString()));
        var enlace = Assert.Single(cuerpo.GetProperty("enlaces").EnumerateArray());
        Assert.Equal("recuperar_password", enlace.GetProperty("proposito").GetString());
        Assert.Equal("vigente", enlace.GetProperty("estado").GetString());
        // Nunca sale el cuerpo del correo ni el enlace con su token.
        Assert.DoesNotContain("token", texto, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("html", texto, StringComparison.OrdinalIgnoreCase);

        // Al usarse el enlace, queda como usado.
        await using (var c = Dueno())
        {
            await c.ExecuteAsync("UPDATE seguridad.token_un_uso SET usado_en = now() WHERE usuario_id = @id", new { id });
        }
        var despues = JsonElement.Parse((await Pedir("GET", $"/api/v1/usuarios/{id}/correos", adm)).Texto);
        Assert.Equal("usado", despues.GetProperty("enlaces")[0].GetProperty("estado").GetString());
    }

    [Fact]
    public async Task SoloElAdministradorLosVeYUnaCuentaQueNoExisteDa404()
    {
        var (admId, _) = await CrearUsuario(Rol.Administrador);
        var adm = await Sesion(admId);
        var (gesId, _) = await CrearUsuario(Rol.Gestor);
        var (ciuId, _) = await CrearUsuario(Rol.Ciudadano);

        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", $"/api/v1/usuarios/{ciuId}/correos", await Sesion(gesId))).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", $"/api/v1/usuarios/{ciuId}/correos", await Sesion(ciuId))).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("GET", "/api/v1/usuarios/999999999/correos", adm)).Estado);
        var vacia = JsonElement.Parse((await Pedir("GET", $"/api/v1/usuarios/{ciuId}/correos", adm)).Texto);
        Assert.Equal(0, vacia.GetProperty("correos").GetArrayLength());
    }
}
