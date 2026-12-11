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
/// #837: el ciudadano elimina su cuenta y después se registra otra vez con los mismos datos; al probar su identidad, la
/// cuenta nueva se une a la misma persona del padrón, con sus predios.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class EliminarCuentaPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";
    private const string Ruta = "/api/v1/cuentas/actual/eliminacion";

    private static string Dueno => Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private HttpClient Cliente(string? cookie = null)
    {
        var http = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        if (cookie is not null)
        {
            http.DefaultRequestHeaders.Add("Cookie", cookie);
        }
        return http;
    }

    private async Task<(HttpStatusCode Estado, string? Cookie)> Login(string correo, string clave = Clave)
    {
        using var http = Cliente();
        var r = await http.PostAsJsonAsync(U("/api/v1/sesiones"), new { correo, contrasena = clave });
        return (r.StatusCode, r.Headers.TryGetValues("Set-Cookie", out var v) ? v.First().Split(';')[0] : null);
    }

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo, HttpResponseMessage Respuesta)> Pedir(string metodo, string ruta, string? cookie, object? cuerpo = null)
    {
        using var http = Cliente(cookie);
        using var req = new HttpRequestMessage(new HttpMethod(metodo), U(ruta)) { Content = cuerpo is null ? null : JsonContent.Create(cuerpo) };
        var r = await http.SendAsync(req);
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 && texto[0] is '{' or '[' ? JsonElement.Parse(texto) : default, r);
    }

    /// <summary>Ciudadano verificado, con contraseña real, identidad probada, celular propio y un predio a su nombre.</summary>
    private static async Task<(UsuarioId Id, string Correo, string Curp, string Celular, long Persona, Guid Predio)> Ciudadano()
    {
        var id = await Escenario.Usuario(Rol.Ciudadano);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        var celular = "+52" + Escenario.CelularUnico();
        await using var c = new NpgsqlConnection(Dueno);
        var (correo, curp, persona) = await c.QuerySingleAsync<(string, string, long)>(
            """
            UPDATE seguridad.usuario u SET password_hash = @hash, estado = 'verificada', celular = @celular
              FROM padron.persona p
             WHERE u.usuario_id = @id AND p.persona_id = u.persona_id
            RETURNING u.correo::text, p.curp::text, p.persona_id
            """,
            new { hash, celular, id = id.Valor });
        var (_, predio) = await Escenario.Predio(new PersonaId(persona));
        return (id, correo, curp, celular, persona, predio);
    }

    private async Task<string?> UltimoAsuntoPara(string correo)
    {
        await using var c = await api.Fuente.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<string?>(
            "SELECT payload->>'asunto' FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
            new { correo });
    }

    [Fact]
    public async Task Cta_837_EliminaSuCuentaYSeRegistraOtraVezConLosMismosDatos()
    {
        var yo = await Ciudadano();
        var (_, cookie) = await Login(yo.Correo);
        Assert.NotNull(cookie);

        // Con un trámite abierto no se puede: dice cuál.
        var (creado, tramite, _) = await Pedir("POST", "/api/v1/tramites", cookie, new { tipo = "cedula", predio = yo.Predio });
        Assert.Equal(HttpStatusCode.Created, creado);
        var folio = tramite.GetProperty("folio").GetString()!;
        var (abierto, problema, _) = await Pedir("POST", Ruta, cookie, new { contrasena = Clave });
        Assert.Equal(HttpStatusCode.Conflict, abierto);
        Assert.Contains(folio, problema.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", $"/api/v1/tramites/{folio}/cancelar", cookie)).Estado);

        // Con otra contraseña tampoco, y cuenta como intento fallido.
        var (mala, _, _) = await Pedir("POST", Ruta, cookie, new { contrasena = "otra-contrasena-larga" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mala);
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT intentos_fallidos FROM seguridad.usuario WHERE usuario_id = @u", new { u = yo.Id.Valor }));

        var (eliminada, _, respuesta) = await Pedir("POST", Ruta, cookie, new { contrasena = Clave });
        Assert.Equal(HttpStatusCode.NoContent, eliminada);
        Assert.Contains(respuesta.Headers.GetValues("Set-Cookie"), v => v.Contains("Max-Age=0", StringComparison.OrdinalIgnoreCase) || v.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir("GET", "/api/v1/sesiones/actual", cookie)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(yo.Correo)).Estado);
        Assert.Equal("Eliminamos tu cuenta · Catastro de Coatzacoalcos", await UltimoAsuntoPara(yo.Correo));
        Assert.Equal(1, await Escenario.Escalar<int>(
            "SELECT count(*) FROM auditoria.bitacora WHERE accion = 'ELIMINAR_CUENTA' AND entidad_id = @u", new { u = yo.Id.Valor.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        // En Administración → Usuarios se ve que la eliminó su dueño, y no se reactiva.
        var adm = await Escenario.Usuario(Rol.Administrador);
        var deAdm = $"{Sesiones.Sesion.Cookie}={await Escenario.Sesion(adm, Rol.Administrador)}";
        var (_, ficha, _) = await Pedir("GET", $"/api/v1/usuarios/{yo.Id.Valor}", deAdm);
        Assert.Equal(JsonValueKind.String, ficha.GetProperty("eliminada_en").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id.Valor}/reactivar", deAdm, new { motivo = "Probar con una eliminada" })).Estado);

        // Se registra otra vez con el mismo correo, la misma CURP y el mismo celular.
        var (registro, cuerpo, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "Prueba",
            primer_apellido = "Integración",
            curp = yo.Curp,
            correo = yo.Correo,
            celular = yo.Celular[3..],
            contrasena = Clave,
        });
        Assert.True(registro == HttpStatusCode.Created, cuerpo.ToString());
        var nueva = new UsuarioId(await Escenario.Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @c::citext", new { c = yo.Correo }));
        Assert.NotEqual(yo.Id, nueva);

        // Al probar su identidad, la cuenta nueva se une a la misma persona del padrón (la de su predio).
        var g = await Escenario.Usuario(Rol.Gestor);
        await using (var tx = await api.Pg.Iniciar(new Contexto(new Actor(g, await Escenario.PersonaDe(g), Rol.Gestor), Guid.CreateVersion7())))
        {
            Assert.Null(await tx.ProbarIdentidad(nueva));
            await tx.Confirmar();
        }
        Assert.Equal(yo.Persona, (await Escenario.PersonaDe(nueva)).Valor);
    }

    [Fact]
    public async Task Cta_837_ConTotpPideElSegundoFactorYElPersonalNoSeElimina()
    {
        var yo = await Ciudadano();
        await Escenario.Sql("UPDATE seguridad.usuario SET totp_secreto_cifrado = '\\x00'::bytea WHERE usuario_id = @u", new { u = yo.Id.Valor });
        var cookie = $"{Sesiones.Sesion.Cookie}={await Escenario.Sesion(yo.Id, Rol.Ciudadano)}";
        var (estado, problema, _) = await Pedir("POST", Ruta, cookie, new { contrasena = Clave });
        Assert.Equal(HttpStatusCode.Forbidden, estado);
        Assert.EndsWith("segundo-factor-reciente", problema.GetProperty("type").GetString(), StringComparison.Ordinal);

        var ges = await Escenario.Usuario(Rol.Gestor);
        var deGestor = $"{Sesiones.Sesion.Cookie}={await Escenario.Sesion(ges, Rol.Gestor)}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", Ruta, deGestor, new { contrasena = Clave })).Estado);
        Assert.Equal("verificada", await Escenario.Escalar<string>("SELECT estado::text FROM seguridad.usuario WHERE usuario_id = @u", new { u = yo.Id.Valor }));
    }
}
