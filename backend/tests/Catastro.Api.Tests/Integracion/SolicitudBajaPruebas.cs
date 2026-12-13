using System.Globalization;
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
/// #914 (RF-CTA-14): el ciudadano y la persona moral no eliminan su cuenta: solicitan la baja con un motivo y el
/// Administrador la acepta (la cuenta queda de baja y se puede reactivar) o la rechaza con motivo.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class SolicitudBajaPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";
    private const string Ruta = "/api/v1/cuentas/actual/solicitud-baja";
    private const string Lista = "/api/v1/usuarios/solicitudes-baja";
    private const string Motivo = "Ya no uso el catastro y quiero cerrar mi cuenta";

    private static NpgsqlConnection Dueno() => new(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));

    private sealed record Cuenta(long Id, string Correo, string Cookie);

    /// <summary>Cuenta verificada del rol, con la contraseña <see cref="Clave"/> y una sesión (con segundo factor reciente si <paramref name="mfa"/>).</summary>
    private static async Task<Cuenta> Crear(Rol rol, bool mfa = true)
    {
        var id = await Escenario.Usuario(rol);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        await using var c = Dueno();
        var correo = await c.QuerySingleAsync<string>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = 'verificada' WHERE usuario_id = @id RETURNING correo::text",
            new { hash, id = id.Valor });
        var sesion = await c.ExecuteScalarAsync<Guid>(
            "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@u, now() + interval '1 hour', CASE WHEN @mfa THEN now() END) RETURNING sesion_id",
            new { u = id.Valor, mfa });
        return new Cuenta(id.Valor, correo, $"{Sesiones.Sesion.Cookie}={sesion}");
    }

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Pedir(string metodo, string ruta, string? cookie, object? cuerpo = null)
    {
        using var http = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var req = new HttpRequestMessage(new HttpMethod(metodo), new Uri(ruta, UriKind.Relative)) { Content = cuerpo is null ? null : JsonContent.Create(cuerpo) };
        if (cookie is not null)
        {
            req.Headers.Add("Cookie", cookie);
        }
        var r = await http.SendAsync(req);
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default);
    }

    private async Task<string?> UltimoAsuntoPara(string correo)
    {
        await using var c = await api.Fuente.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<string?>(
            "SELECT payload->>'asunto' FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
            new { correo });
    }

    private async Task<string> UltimoCuerpoPara(string correo)
    {
        await using var c = await api.Fuente.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<string>(
            "SELECT payload::text FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
            new { correo }) ?? "";
    }

    private static Task<string> Estado(long usuario) =>
        Escenario.Escalar<string>("SELECT estado::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = usuario });

    private static Task<int> Eventos(string accion, long usuario) =>
        Escenario.Escalar<int>("SELECT count(*) FROM auditoria.bitacora WHERE accion = @a AND entidad_id = @u",
            new { a = accion, u = usuario.ToString(CultureInfo.InvariantCulture) });

    private async Task<long> Solicitar(Cuenta c)
    {
        var (estado, cuerpo) = await Pedir("POST", Ruta, c.Cookie, new { motivo = Motivo, contrasena = Clave });
        Assert.True(estado == HttpStatusCode.Created, cuerpo.ToString());
        return cuerpo.GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task Cta_914_SolicitaListaYElAdministradorAcepta()
    {
        var yo = await Crear(Rol.Ciudadano);
        Assert.Equal(JsonValueKind.Null, (await Pedir("GET", Ruta, yo.Cookie)).Cuerpo.GetProperty("solicitud").ValueKind);

        var (creada, cuerpo) = await Pedir("POST", Ruta, yo.Cookie, new { motivo = Motivo, contrasena = Clave });
        Assert.Equal(HttpStatusCode.Created, creada);
        Assert.Equal("pendiente", cuerpo.GetProperty("estado").GetString());
        var id = cuerpo.GetProperty("id").GetInt64();

        // La cuenta sigue activa y puede ver su solicitud.
        Assert.Equal("verificada", await Estado(yo.Id));
        Assert.Equal(HttpStatusCode.OK, (await Pedir("GET", "/api/v1/sesiones/actual", yo.Cookie)).Estado);
        var (_, mia) = await Pedir("GET", Ruta, yo.Cookie);
        Assert.Equal(id, mia.GetProperty("solicitud").GetProperty("id").GetInt64());
        Assert.Equal("Recibimos tu solicitud de baja · Catastro de Coatzacoalcos", await UltimoAsuntoPara(yo.Correo));
        Assert.Equal(1, await Eventos("SOLICITAR_BAJA", yo.Id));

        // El Administrador la ve y la acepta.
        var adm = await Crear(Rol.Administrador);
        var (_, lista) = await Pedir("GET", Lista, adm.Cookie);
        var fila = lista.GetProperty("elementos").EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == id);
        Assert.Equal(yo.Id, fila.GetProperty("usuario").GetInt64());
        Assert.Equal(yo.Correo, fila.GetProperty("correo").GetString());
        Assert.Equal("CIU", fila.GetProperty("rol").GetString());
        Assert.Equal(Motivo, fila.GetProperty("motivo").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"{Lista}/{id}/decision", adm.Cookie, new { aprobar = true, motivo = "Sin trámites abiertos" })).Estado);
        Assert.Equal("baja", await Estado(yo.Id));
        Assert.False(await Escenario.Escalar<bool>("SELECT eliminada_en IS NOT NULL FROM seguridad.usuario WHERE usuario_id = @u", new { u = yo.Id }));
        Assert.Equal(0, await Escenario.Escalar<int>("SELECT count(*) FROM seguridad.sesion WHERE usuario_id = @u AND revocada_en IS NULL", new { u = yo.Id }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir("GET", "/api/v1/sesiones/actual", yo.Cookie)).Estado);
        Assert.Equal("Dimos de baja tu cuenta · Catastro de Coatzacoalcos", await UltimoAsuntoPara(yo.Correo));
        Assert.Equal(1, await Eventos("BAJA", yo.Id));
        Assert.Equal("aprobada", await Escenario.Escalar<string>("SELECT estado FROM seguridad.solicitud_baja WHERE solicitud_id = @i", new { i = id }));

        // Ya no está en la lista, no se decide dos veces y, como cualquier baja, se puede reactivar.
        Assert.DoesNotContain((await Pedir("GET", Lista, adm.Cookie)).Cuerpo.GetProperty("elementos").EnumerateArray(), e => e.GetProperty("id").GetInt64() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("POST", $"{Lista}/{id}/decision", adm.Cookie, new { aprobar = true, motivo = "Otra vez lo mismo" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id}/reactivar", adm.Cookie, new { motivo = "La persona cambió de opinión" })).Estado);
        Assert.Equal("verificada", await Estado(yo.Id));
    }

    [Fact]
    public async Task Cta_914_ElAdministradorRechazaConMotivoYLaCuentaSigueActiva()
    {
        var yo = await Crear(Rol.Moral);
        var id = await Solicitar(yo);
        var adm = await Crear(Rol.Administrador);

        // El motivo del rechazo es obligatorio (5 a 500).
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", $"{Lista}/{id}/decision", adm.Cookie, new { aprobar = false, motivo = "no" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"{Lista}/{id}/decision", adm.Cookie, new { aprobar = false, motivo = "Tienes un convenio de pago vigente" })).Estado);

        Assert.Equal("verificada", await Estado(yo.Id));
        Assert.Equal("Sobre tu solicitud de baja · Catastro de Coatzacoalcos", await UltimoAsuntoPara(yo.Correo));
        Assert.Contains("Tienes un convenio de pago vigente", await UltimoCuerpoPara(yo.Correo), StringComparison.Ordinal);
        Assert.Equal(1, await Eventos("RECHAZAR_BAJA", yo.Id));
        var (_, mia) = await Pedir("GET", Ruta, yo.Cookie);
        Assert.Equal("rechazada", mia.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Equal("Tienes un convenio de pago vigente", mia.GetProperty("solicitud").GetProperty("motivo_decision").GetString());

        // Con la solicitud decidida puede pedir otra.
        await Solicitar(yo);
    }

    [Fact]
    public async Task Cta_914_NoSePideConTramitesAbiertosNiDosVecesNiConContrasenaMala()
    {
        var yo = await Crear(Rol.Ciudadano);

        // Con otra contraseña no se crea y cuenta como intento fallido.
        var (mala, _) = await Pedir("POST", Ruta, yo.Cookie, new { motivo = Motivo, contrasena = "otra-contrasena-larga" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mala);
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT intentos_fallidos FROM seguridad.usuario WHERE usuario_id = @u", new { u = yo.Id }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", Ruta, yo.Cookie, new { motivo = "corto", contrasena = Clave })).Estado);
        Assert.Equal(0, await Escenario.Escalar<int>("SELECT count(*) FROM seguridad.solicitud_baja WHERE usuario_id = @u", new { u = yo.Id }));

        // Un trámite abierto lo impide y dice cuál es.
        var persona = await Escenario.PersonaDe(new UsuarioId(yo.Id));
        var (_, predio) = await Escenario.Predio(persona);
        var (creado, tramite) = await Pedir("POST", "/api/v1/tramites", yo.Cookie, new { tipo = "cedula", predio });
        Assert.Equal(HttpStatusCode.Created, creado);
        var folio = tramite.GetProperty("folio").GetString()!;
        var (abierto, problema) = await Pedir("POST", Ruta, yo.Cookie, new { motivo = Motivo, contrasena = Clave });
        Assert.Equal(HttpStatusCode.Conflict, abierto);
        Assert.Contains(folio, problema.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", $"/api/v1/tramites/{folio}/cancelar", yo.Cookie)).Estado);

        // Una pendiente por cuenta.
        await Solicitar(yo);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", Ruta, yo.Cookie, new { motivo = Motivo, contrasena = Clave })).Estado);
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT count(*) FROM seguridad.solicitud_baja WHERE usuario_id = @u", new { u = yo.Id }));
    }

    [Fact]
    public async Task Cta_914_AlAceptarConTramiteAbiertoNoSeDaDeBaja()
    {
        var yo = await Crear(Rol.Ciudadano);
        var id = await Solicitar(yo);
        var persona = await Escenario.PersonaDe(new UsuarioId(yo.Id));
        var (_, predio) = await Escenario.Predio(persona);
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/tramites", yo.Cookie, new { tipo = "cedula", predio })).Estado);

        var adm = await Crear(Rol.Administrador);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"{Lista}/{id}/decision", adm.Cookie, new { aprobar = true, motivo = "Sin trámites abiertos" })).Estado);
        Assert.Equal("verificada", await Estado(yo.Id));
        Assert.Equal("pendiente", await Escenario.Escalar<string>("SELECT estado FROM seguridad.solicitud_baja WHERE solicitud_id = @i", new { i = id }));
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("POST", $"{Lista}/{long.MaxValue}/decision", adm.Cookie, new { aprobar = false, motivo = "No existe" })).Estado);
    }

    [Fact]
    public async Task Cta_914_ElPersonalNoLaPideYElPermisoYElSegundoFactorSeExigen()
    {
        foreach (var rol in new[] { Rol.Gestor, Rol.Administrador })
        {
            var personal = await Crear(rol);
            Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", Ruta, personal.Cookie, new { motivo = Motivo, contrasena = Clave })).Estado);
        }

        // Con TOTP, la sesión debe estar elevada.
        var conTotp = await Crear(Rol.Ciudadano, mfa: false);
        await Escenario.Sql("UPDATE seguridad.usuario SET totp_secreto_cifrado = '\\x00'::bytea WHERE usuario_id = @u", new { u = conTotp.Id });
        var (estado, problema) = await Pedir("POST", Ruta, conTotp.Cookie, new { motivo = Motivo, contrasena = Clave });
        Assert.Equal(HttpStatusCode.Forbidden, estado);
        Assert.EndsWith("segundo-factor-reciente", problema.GetProperty("type").GetString(), StringComparison.Ordinal);

        // Listar y decidir piden el permiso de usuarios; decidir, además, segundo factor reciente.
        var yo = await Crear(Rol.Ciudadano);
        var id = await Solicitar(yo);
        var ges = await Crear(Rol.Gestor);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", Lista, ges.Cookie)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", $"{Lista}/{id}/decision", ges.Cookie, new { aprobar = false, motivo = "No te toca" })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", Lista, yo.Cookie)).Estado);
        var admVieja = await Crear(Rol.Administrador);
        await Escenario.Sql("UPDATE seguridad.sesion SET mfa_en = now() - interval '2 hours' WHERE usuario_id = @u", new { u = admVieja.Id });
        var (sin, p2) = await Pedir("POST", $"{Lista}/{id}/decision", admVieja.Cookie, new { aprobar = false, motivo = "Falta el segundo factor" });
        Assert.Equal(HttpStatusCode.Forbidden, sin);
        Assert.EndsWith("segundo-factor-reciente", p2.GetProperty("type").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("GET", Lista, admVieja.Cookie)).Estado);
        Assert.Equal("pendiente", await Escenario.Escalar<string>("SELECT estado FROM seguridad.solicitud_baja WHERE solicitud_id = @i", new { i = id }));
    }

    [Fact]
    public async Task Cta_914_SiElAdministradorLaDaDeBajaDirectoLaSolicitudQuedaAtendida()
    {
        var yo = await Crear(Rol.Ciudadano);
        var id = await Solicitar(yo);
        var adm = await Crear(Rol.Administrador);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id}/baja", adm.Cookie, new { motivo = "La persona lo pidió en ventanilla" })).Estado);
        Assert.Equal("aprobada", await Escenario.Escalar<string>("SELECT estado FROM seguridad.solicitud_baja WHERE solicitud_id = @i", new { i = id }));
    }
}
