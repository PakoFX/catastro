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
/// #768: cada intento de inicio de sesión queda con su motivo, IP y navegador; el Administrador los ve, ve las cuentas e
/// IP con ráfagas de fallos, y el dueño recibe un correo cuando su cuenta se bloquea.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class AccesosPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";
    private const string Navegador = "PruebaNavegador/1.0 (#768)";

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private static async Task<(long Id, string Correo)> CrearUsuario(Rol rol, string estado = "verificada")
    {
        var id = await Escenario.Usuario(rol);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        await using var c = Dueno();
        var correo = await c.QuerySingleAsync<string>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = @estado::catalogo.estado_usuario WHERE usuario_id = @id RETURNING correo::text",
            new { hash, estado, id = id.Valor });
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
        req.Headers.UserAgent.ParseAdd(Navegador);
        if (cookie is not null)
        {
            req.Headers.Add("Cookie", cookie);
        }
        var r = await http.SendAsync(req);
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    private Task<(HttpStatusCode Estado, string Texto)> Login(string correo, string clave) =>
        Pedir("POST", "/api/v1/sesiones", null, new { correo, contrasena = clave });

    private static async Task<T> Escalar<T>(string sql, object? args = null)
    {
        await using var c = Dueno();
        return await c.ExecuteScalarAsync<T>(sql, args) ?? throw new InvalidOperationException(sql);
    }

    private async Task<JsonElement> Accesos(string adm, string filtro)
    {
        var (estado, texto) = await Pedir("GET", $"/api/v1/accesos?{filtro}", adm);
        Assert.Equal(HttpStatusCode.OK, estado);
        return JsonElement.Parse(texto);
    }

    private static string[] Motivos(JsonElement lista) =>
        [.. lista.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("motivo").GetString() ?? "exito")];

    [Fact]
    public async Task CadaIntentoQuedaConSuMotivoYElDuenoSabeDelBloqueo()
    {
        var (id, correo) = await CrearUsuario(Rol.Ciudadano);
        var adm = await Sesion((await CrearUsuario(Rol.Administrador)).Id);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(correo, "otra-contrasena-mala")).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(correo, Clave)).Estado);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(correo, $"mala-{i}-xxxxxxxx")).Estado);
        }
        // El quinto fallo seguido bloquea la cuenta y queda como «se_bloqueo». Bloqueada, ni la correcta entra, y el
        // intento queda como «bloqueada», sin revisar la contraseña.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(correo, Clave)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(correo, "otra-mas-durante-el-bloqueo")).Estado);

        var todos = await Accesos(adm, $"usuario={id}");
        Assert.Equal(9, todos.GetProperty("total").GetInt64());
        Assert.Equal(
            ["bloqueada", "bloqueada", "se_bloqueo", "contrasena", "contrasena", "contrasena", "contrasena", "exito", "contrasena"],
            Motivos(todos));
        var primero = todos.GetProperty("elementos")[0];
        Assert.Equal(id, primero.GetProperty("usuario").GetProperty("id").GetInt64());
        Assert.Equal(correo, primero.GetProperty("usuario").GetProperty("correo").GetString());
        Assert.Equal(Navegador, primero.GetProperty("agente").GetString());

        var exitosos = await Accesos(adm, $"usuario={id}&exito=true");
        Assert.Equal(1, exitosos.GetProperty("total").GetInt64());
        Assert.True(exitosos.GetProperty("elementos")[0].GetProperty("exito").GetBoolean());
        Assert.Equal(8, (await Accesos(adm, $"usuario={id}&exito=false")).GetProperty("total").GetInt64());

        // La sesión que se abrió guarda el navegador.
        Assert.Equal(Navegador, await Escalar<string>("SELECT user_agent FROM seguridad.sesion WHERE usuario_id = @id", new { id }));

        // Un solo correo al dueño, aunque siga habiendo intentos durante el bloqueo.
        Assert.Equal(1L, await Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'asunto' LIKE 'Bloqueamos tu cuenta%'",
            new { correo }));
    }

    [Fact]
    public async Task UnCorreoSinCuentaYUnaCuentaDadaDeBajaTambienQuedan()
    {
        var antes = await Escalar<long>("SELECT count(*) FROM seguridad.intento_acceso WHERE usuario_id IS NULL AND motivo = 'inexistente'");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login($"{Guid.CreateVersion7():N}@correo.mx", Clave)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("esto no es un correo", Clave)).Estado);
        Assert.True(await Escalar<long>("SELECT count(*) FROM seguridad.intento_acceso WHERE usuario_id IS NULL AND motivo = 'inexistente'") >= antes + 2);

        // Con la contraseña correcta, una cuenta de baja da 403 y queda como «inactiva»; no suma al contador.
        var (id, correo) = await CrearUsuario(Rol.Ciudadano, "baja");
        Assert.Equal(HttpStatusCode.Forbidden, (await Login(correo, Clave)).Estado);
        var adm = await Sesion((await CrearUsuario(Rol.Administrador)).Id);
        Assert.Equal(["inactiva"], Motivos(await Accesos(adm, $"usuario={id}")));
        Assert.Equal(0, await Escalar<int>("SELECT intentos_fallidos FROM seguridad.usuario WHERE usuario_id = @id", new { id }));
    }

    [Fact]
    public async Task ElAdministradorVeLasCuentasEIpConRafagasDeLaUltimaHora()
    {
        var (atacada, correo) = await CrearUsuario(Rol.Ciudadano);
        var (tranquila, _) = await CrearUsuario(Rol.Ciudadano);
        var ip = $"198.51.100.{Random.Shared.Next(1, 255)}";
        var ipVieja = $"203.0.113.{Random.Shared.Next(1, 255)}";
        await using (var c = Dueno())
        {
            // La cuenta atacada: 12 fallos desde la misma IP. La tranquila: 9, debajo del umbral.
            await c.ExecuteAsync(
                "INSERT INTO seguridad.intento_acceso (usuario_id, ip, exito, motivo, ocurrido_en) SELECT @atacada, @ip::inet, false, 'contrasena', now() - g * interval '1 minute' FROM generate_series(1, 12) g",
                new { atacada, ip });
            await c.ExecuteAsync(
                "INSERT INTO seguridad.intento_acceso (usuario_id, exito, motivo, ocurrido_en) SELECT @tranquila, false, 'contrasena', now() - g * interval '1 minute' FROM generate_series(1, 9) g",
                new { tranquila });
            // Fuera de la ventana de una hora no cuentan.
            await c.ExecuteAsync(
                "INSERT INTO seguridad.intento_acceso (ip, exito, motivo, ocurrido_en) SELECT @ipVieja::inet, false, 'inexistente', now() - interval '2 hours' FROM generate_series(1, 15)",
                new { ipVieja });
        }
        var adm = await Sesion((await CrearUsuario(Rol.Administrador)).Id);
        var (estado, texto) = await Pedir("GET", "/api/v1/accesos/sospechosos", adm);
        Assert.Equal(HttpStatusCode.OK, estado);
        var lista = JsonElement.Parse(texto).GetProperty("elementos").EnumerateArray().ToList();

        var cuenta = Assert.Single(lista, e => e.GetProperty("usuario").ValueKind == JsonValueKind.Object
            && e.GetProperty("usuario").GetProperty("id").GetInt64() == atacada);
        Assert.Equal(12, cuenta.GetProperty("fallos").GetInt64());
        Assert.Equal(correo, cuenta.GetProperty("usuario").GetProperty("correo").GetString());
        var porIp = Assert.Single(lista, e => e.GetProperty("ip").GetString() == ip);
        Assert.Equal(12, porIp.GetProperty("fallos").GetInt64());
        Assert.DoesNotContain(lista, e => e.GetProperty("usuario").ValueKind == JsonValueKind.Object
            && e.GetProperty("usuario").GetProperty("id").GetInt64() == tranquila);
        Assert.DoesNotContain(lista, e => e.GetProperty("ip").GetString() == ipVieja);

        // Y con el filtro por IP salen los intentos de esa IP.
        Assert.Equal(12, (await Accesos(adm, $"ip={ip}")).GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task SoloElAdministradorLosVeYLaIpSeValida()
    {
        var gestor = await Sesion((await CrearUsuario(Rol.Gestor)).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", "/api/v1/accesos", gestor)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", "/api/v1/accesos/sospechosos", gestor)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir("GET", "/api/v1/accesos", null)).Estado);

        var adm = await Sesion((await CrearUsuario(Rol.Administrador)).Id);
        var (estado, texto) = await Pedir("GET", "/api/v1/accesos?ip=no-es-ip", adm);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Contains("ip", texto, StringComparison.Ordinal);
    }
}
