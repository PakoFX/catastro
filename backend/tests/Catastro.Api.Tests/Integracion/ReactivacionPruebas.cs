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
/// #592: una cuenta dada de baja se puede reactivar. La persona pide la reactivación con un enlace de su correo y el
/// Administrador la aprueba o la rechaza; el Administrador también la reactiva directo.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class ReactivacionPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private sealed record UsuarioPrueba(long Id, string Correo);

    /// <summary>Cuenta verificada del rol, con la contraseña <see cref="Clave"/>.</summary>
    private static async Task<UsuarioPrueba> CrearUsuario(Rol rol)
    {
        var id = await Escenario.Usuario(rol);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        await using var c = Dueno();
        var correo = await c.QuerySingleAsync<string>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = 'verificada' WHERE usuario_id = @id RETURNING correo::text",
            new { hash, id = id.Valor });
        return new UsuarioPrueba(id.Valor, correo);
    }

    private static async Task<string> Sesion(long usuario, bool mfa)
    {
        await using var c = Dueno();
        var id = await c.ExecuteScalarAsync<Guid>(
            "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@usuario, now() + interval '1 hour', CASE WHEN @mfa THEN now() END) RETURNING sesion_id",
            new { usuario, mfa });
        return $"{Catastro.Api.Sesiones.Sesion.Cookie}={id}";
    }

    private static async Task<(UsuarioPrueba Usuario, string Cookie)> Adm()
    {
        var u = await CrearUsuario(Rol.Administrador);
        return (u, await Sesion(u.Id, true));
    }

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Pedir(string metodo, string ruta, string? cookie, object? cuerpo = null)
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
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private async Task<HttpStatusCode> Login(string correo) =>
        (await Pedir("POST", "/api/v1/sesiones", null, new { correo, contrasena = Clave })).Estado;

    private async Task<string> UltimoHtmlPara(string correo)
    {
        await using var c = await api.Fuente.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<string>(
            "SELECT payload->>'html' FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
            new { correo }) ?? throw new InvalidOperationException("no hay correo en la cola");
    }

    private static string Token(string html) => html.Split("reactivar-cuenta?token=")[1].Split('"')[0];

    /// <summary>La cuenta, dada de baja por un Administrador.</summary>
    private async Task<UsuarioPrueba> DadaDeBaja(string cookieAdm, Rol rol = Rol.Ciudadano)
    {
        var u = await CrearUsuario(rol);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{u.Id}/baja", cookieAdm, new { motivo = "Cuenta duplicada" })).Estado);
        Assert.NotEqual(HttpStatusCode.NoContent, await Login(u.Correo));
        return u;
    }

    /// <summary>El enlace que llega al correo y la solicitud que se deja con él.</summary>
    private async Task<string> Enlace(string correo)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reactivacion/enlace", null, new { correo })).Estado);
        var html = await UltimoHtmlPara(correo);
        Assert.Contains("http://localhost:5173/reactivar-cuenta?token=", html, StringComparison.Ordinal);
        return Token(html);
    }

    private async Task<long> SolicitudDe(long usuario, string cookieAdm)
    {
        var (estado, lista) = await Pedir("GET", "/api/v1/usuarios/reactivaciones", cookieAdm);
        Assert.Equal(HttpStatusCode.OK, estado);
        return lista.GetProperty("elementos").EnumerateArray()
            .Single(e => e.GetProperty("usuario").GetInt64() == usuario).GetProperty("id").GetInt64();
    }

    /// <summary>#631: una cuenta bloqueada que se da de baja vuelve bloqueada.</summary>
    [Fact]
    public async Task UnaCuentaBloqueadaVuelveBloqueada()
    {
        var (_, adm) = await Adm();
        var u = await CrearUsuario(Rol.Ciudadano);
        foreach (var paso in new[] { "bloquear", "baja", "reactivar" })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{u.Id}/{paso}", adm, new { motivo = "Uso indebido de la cuenta" })).Estado);
        }
        Assert.NotEqual(HttpStatusCode.OK, await Login(u.Correo));
        Assert.Contains("sigue bloqueada", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{u.Id}/desbloquear", adm)).Estado);
        Assert.Equal("verificada", await Escenario.Escalar<string>("SELECT estado::text FROM seguridad.usuario WHERE usuario_id = @id", new { id = u.Id }));
    }

    /// <summary>
    /// #619 (el caso del profe): quien fue dado de baja y se registra otra vez con su CURP no abre otra cuenta. La
    /// pantalla dice que la CURP es de una cuenta dada de baja y al correo de esa cuenta le llega el enlace para reactivarla.
    /// </summary>
    [Fact]
    public async Task RegistrarseOtraVezConLaCurpDeUnaCuentaDadaDeBajaLlevaAReactivarla()
    {
        var (_, adm) = await Adm();
        var u = await DadaDeBaja(adm);
        await using var c = Dueno();
        var curp = await c.QuerySingleAsync<string>(
            "SELECT p.curp::text FROM seguridad.usuario JOIN padron.persona p USING (persona_id) WHERE usuario_id = @id", new { id = u.Id });
        var nuevo = $"{Guid.CreateVersion7():N}@correo.mx";
        var (estado, cuerpo) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp,
            correo = nuevo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.True(estado == HttpStatusCode.UnprocessableEntity, cuerpo.ToString());
        Assert.Contains("dada de baja", cuerpo.GetProperty("campos").GetProperty("curp").GetString(), StringComparison.Ordinal);
        Assert.Contains("reactivar-cuenta?token=", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
        Assert.Equal(0L, await c.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario WHERE correo = @nuevo::citext", new { nuevo }));
    }

    [Fact]
    public async Task LaPersonaPideReactivarSuCuentaYElAdministradorLaAprueba()
    {
        var (_, adm) = await Adm();
        var u = await DadaDeBaja(adm);
        var token = await Enlace(u.Correo);

        // Un motivo corto no gasta el enlace; el enlace sirve una sola vez.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas/reactivacion", null, new { token, motivo = "porfa" })).Estado);
        var motivo = "Me dieron de baja por error; sigo siendo dueña de mi predio";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/cuentas/reactivacion", null, new { token, motivo })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas/reactivacion", null, new { token, motivo })).Estado);
        Assert.Contains("Tu solicitud está en revisión", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
        // Pedirla no la reactiva.
        Assert.NotEqual(HttpStatusCode.NoContent, await Login(u.Correo));

        // Solo el Administrador la ve y la decide, con segundo factor reciente y motivo.
        var (otro, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync(new Uri("/api/v1/usuarios/reactivaciones", UriKind.Relative))).StatusCode);
        var id = await SolicitudDe(u.Id, adm);
        var (_, lista) = await Pedir("GET", "/api/v1/usuarios/reactivaciones", adm);
        Assert.Equal(motivo, lista.GetProperty("elementos").EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == id).GetProperty("motivo").GetString());
        var decision = $"/api/v1/usuarios/reactivaciones/{id}/decision";
        var sinFactor = await Sesion((await CrearUsuario(Rol.Administrador)).Id, false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", decision, sinFactor, new { aprobar = true, motivo = "Acreditó que fue un error" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", decision, adm, new { aprobar = true, motivo = " x " })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", decision, adm, new { aprobar = true, motivo = "Acreditó que fue un error" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("POST", decision, adm, new { aprobar = true, motivo = "Acreditó que fue un error" })).Estado);

        // Vuelve a entrar; le llegó el aviso y quedó en la bitácora.
        Assert.Equal(HttpStatusCode.NoContent, await Login(u.Correo));
        Assert.Contains("Reactivamos tu cuenta", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
        var (_, b) = await Pedir("GET", $"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={u.Id}&accion=reactivar", adm);
        Assert.Equal(1, b.GetProperty("total").GetInt64());
        Assert.Equal("aprobada", await Escenario.Escalar<string>(
            "SELECT estado FROM seguridad.solicitud_reactivacion WHERE solicitud_id = @id", new { id }));
    }

    [Fact]
    public async Task ElAdministradorRechazaLaSolicitudOReactivaDirecto()
    {
        var (yo, adm) = await Adm();
        var u = await DadaDeBaja(adm);
        var token = await Enlace(u.Correo);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/cuentas/reactivacion", null, new { token, motivo = "Quiero volver a usar mi cuenta" })).Estado);

        // Con una solicitud en revisión, el enlace nuevo avisa que sigue en revisión.
        await Escenario.Sql("UPDATE seguridad.token_un_uso SET expira = expira - interval '2 minutes' WHERE usuario_id = @id", new { id = u.Id });
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reactivacion/enlace", null, new { correo = u.Correo })).Estado);
        Assert.Contains("Tu solicitud está en revisión", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);

        var id = await SolicitudDe(u.Id, adm);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/reactivaciones/{id}/decision", adm, new { aprobar = false, motivo = "La baja fue por uso indebido" })).Estado);
        Assert.Contains("No reactivamos tu cuenta", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.NoContent, await Login(u.Correo));

        // Directo: solo cuentas dadas de baja, nunca la propia, con segundo factor reciente.
        var activa = await CrearUsuario(Rol.Gestor);
        var reactivar = $"/api/v1/usuarios/{u.Id}/reactivar";
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{activa.Id}/reactivar", adm, new { motivo = "Probar con una activa" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id}/reactivar", adm, new { motivo = "Probar con la propia" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", reactivar, await Sesion(yo.Id, false), new { motivo = "Sin segundo factor" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", reactivar, adm, new { motivo = "Lo pidió en ventanilla con su INE" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", reactivar, adm, new { motivo = "Lo pidió en ventanilla con su INE" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, await Login(u.Correo));
        Assert.Contains("Reactivamos tu cuenta", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ElEnlaceSoloLlegaAUnaCuentaDadaDeBajaYElRegistroLoOfrece()
    {
        var (_, adm) = await Adm();
        // A una cuenta activa no le llega nada; la respuesta es la misma.
        var activa = await CrearUsuario(Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reactivacion/enlace", null, new { correo = activa.Correo })).Estado);
        Assert.Equal(0, await Escenario.Escalar<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'html' LIKE '%reactivar-cuenta%'", new { correo = activa.Correo }));
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reactivacion/enlace", null, new { correo = $"{Guid.CreateVersion7():N}@correo.mx" })).Estado);

        // Quien se registra otra vez con el correo de una cuenta dada de baja recibe el enlace, no «Ya tienes una cuenta»;
        // la pantalla le dice que el correo ya tiene cuenta (#606).
        var u = await DadaDeBaja(adm);
        var (estado, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = Escenario.CurpUnica().Valor,
            correo = u.Correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        var html = await UltimoHtmlPara(u.Correo);
        Assert.Contains("Tu cuenta está dada de baja", html, StringComparison.Ordinal);

        // Con la cuenta reactivada, el enlace ya no sirve.
        var token = Token(html);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{u.Id}/reactivar", adm, new { motivo = "Reactivada en ventanilla" })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/cuentas/reactivacion", null, new { token, motivo = "Quiero volver a usar mi cuenta" })).Estado);
    }
}
