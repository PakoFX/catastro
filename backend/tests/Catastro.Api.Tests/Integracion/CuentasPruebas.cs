using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// Portadas de crates/api/tests/{registro,login,sesion,totp,cuentas}.rs: la API completa contra PostGIS.
/// La cookie es <c>Secure</c>, así que se pasa a mano (el cliente de pruebas habla http).
/// </summary>
[Trait("Category", "Integracion")]
public sealed class CuentasPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";

    /// <summary>La API a la que se pide; <see cref="FijarReloj"/> la cambia por una con la hora fija.</summary>
    private WebApplicationFactory<Program> fabrica = api;

    /// <summary>Hora fija de la API, si la prueba la fijó; si no, la real.</summary>
    private DateTimeOffset? horaFija;

    /// <summary>
    /// #330: las pruebas de TOTP arman sus códigos a partir de la hora. Con la hora real, si la ventana de 30 s
    /// cambia a media prueba, un código «ya usado» pasa a ser uno nuevo y la API lo acepta. Con la hora fija,
    /// la API y la prueba están siempre en el mismo paso.
    /// </summary>
    private void FijarReloj()
    {
        var ahora = DateTimeOffset.UtcNow;
        horaFija = ahora;
        fabrica = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IReloj>(new RelojFijo(ahora))));
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : IReloj
    {
        public DateTimeOffset Ahora() => ahora;
    }

    private HttpClient Cliente(string? cookie = null)
    {
        var http = fabrica.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        if (cookie is not null)
        {
            http.DefaultRequestHeaders.Add("Cookie", cookie);
        }
        return http;
    }

    private static Uri U(string ruta) => new(ruta, UriKind.Relative);

    private async Task<(HttpStatusCode Estado, string? Cookie)> Login(string correo, string clave)
    {
        using var http = Cliente();
        var r = await http.PostAsJsonAsync(U("/api/v1/sesiones"), new { correo, contrasena = clave });
        var cookie = r.Headers.TryGetValues("Set-Cookie", out var v) ? v.First().Split(';')[0] : null;
        return (r.StatusCode, cookie);
    }

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Pedir(string metodo, string ruta, string? cookie, object? cuerpo = null)
    {
        using var http = Cliente(cookie);
        using var req = new HttpRequestMessage(new HttpMethod(metodo), U(ruta))
        {
            Content = cuerpo is null ? null : JsonContent.Create(cuerpo),
        };
        var r = await http.SendAsync(req);
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 ? JsonElement.Parse(texto) : default);
    }

    /// <summary>Usuario verificado con contraseña real (Argon2) — equivale a comun::crear_usuario.</summary>
    private static async Task<(UsuarioId Id, string Correo)> Usuario(Rol rol)
    {
        var id = await Escenario.Usuario(rol);
        var hash = await new Argon().Hashear(Contrasena.Nueva(Clave));
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var correo = await c.ExecuteScalarAsync<string>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = 'verificada' WHERE usuario_id = @id RETURNING correo::text",
            new { hash, id = id.Valor });
        return (id, correo!);
    }

    private static async Task<string> UltimoHtmlPara(string correo)
    {
        await using var c = await Dueno();
        return await c.ExecuteScalarAsync<string>(
            "SELECT payload->>'html' FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
            new { correo }) ?? throw new InvalidOperationException("no hay correo en la cola");
    }

    private static string Token(string html) => html.Split("token=")[1].Split('"')[0];

    [Fact]
    public async Task Rf_Cta_01_RegistraEncolaVerificacionYRechazaDuplicados()
    {
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var curp = Escenario.CurpUnica().Valor;
        var cuerpo = new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = "una-contrasena-larga",
        };

        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, cuerpo);
        if (estado != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("ERROR RESPUESTA: " + r.ToString());
        }
        Assert.Equal(HttpStatusCode.Created, estado);
        Assert.Equal("pendiente", r.GetProperty("estado").GetString());

        // El correo salió a la cola con un enlace; el token no está en claro en la BD.
        var html = await UltimoHtmlPara(correo);
        Assert.Contains("http://localhost:5173/verificar-correo?token=", html, StringComparison.Ordinal);

        // #606: repetirlo dice en la pantalla que el correo y el celular ya tienen cuenta, avisa a la dueña y no crea otra.
        var (otraVez, r2) = await Pedir("POST", "/api/v1/cuentas", null, cuerpo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otraVez);
        Assert.Equal(["celular", "correo"], r2.GetProperty("campos").EnumerateObject().Select(c => c.Name));
        Assert.Contains("Ya tienes una cuenta", await UltimoHtmlPara(correo), StringComparison.Ordinal);
        await using (var cuenta = await Dueno())
        {
            Assert.Equal(1L, await cuenta.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario WHERE correo = @correo::citext", new { correo }));
        }

        // El enlace verifica una sola vez.
        var token = Token(html);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token })).Estado);

        // Al activarse llega la bienvenida, una sola vez, con el enlace para ligar sus predios.
        var bienvenida = await UltimoHtmlPara(correo);
        Assert.Contains("Tu cuenta está activa", bienvenida, StringComparison.Ordinal);
        Assert.Contains("http://localhost:5173/identidad", bienvenida, StringComparison.Ordinal);
        await using var c = await Dueno();
        Assert.Equal("verificada", await c.ExecuteScalarAsync<string>(
            "SELECT estado::text FROM seguridad.usuario WHERE correo = @correo::citext", new { correo }));
    }

    [Fact]
    public async Task Rf_Cta_04_ElEnlaceYaUsadoDiceQueElCorreoYaEstaConfirmado()
    {
        // #681: abrir otra vez el enlace no es un error si la cuenta ya está verificada.
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var (estado, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = Escenario.CurpUnica().Valor,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = "una-contrasena-larga",
        });
        Assert.Equal(HttpStatusCode.Created, estado);
        var token = Token(await UltimoHtmlPara(correo));

        var (primera, r1) = await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token });
        Assert.Equal(HttpStatusCode.OK, primera);
        Assert.False(r1.GetProperty("ya_verificado").GetBoolean());

        var (segunda, r2) = await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token });
        Assert.Equal(HttpStatusCode.OK, segunda);
        Assert.True(r2.GetProperty("ya_verificado").GetBoolean());

        // La bienvenida no se repite.
        await using (var c = await Dueno())
        {
            Assert.Equal(1L, await c.ExecuteScalarAsync<long>(
                "SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'html' LIKE '%Tu cuenta está activa%'",
                new { correo }));
        }

        // Un token inventado sigue siendo error, sin decir nada de ninguna cuenta.
        var (inventado, r3) = await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = "no-existe-" + Guid.CreateVersion7().ToString("N") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inventado);
        Assert.True(r3.GetProperty("campos").TryGetProperty("token", out _));
    }

    [Fact]
    public async Task Rf_Cta_02_RegistraPersonaMoral()
    {
        var correo = $"{Guid.CreateVersion7():N}@empresa.com";
        var rfc = Escenario.RfcMoralUnico();
        var curp = Escenario.CurpUnica().Valor;
        var cuerpo = new
        {
            tipo_persona = "moral",
            razon_social = "Constructora del Golfo S.A. de C.V.",
            rfc,
            nombre = "Roberto",
            primer_apellido = "Hernández",
            segundo_apellido = "Morales",
            curp,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = "una-contrasena-larga",
        };

        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, cuerpo);
        Assert.Equal(HttpStatusCode.Created, estado);
        Assert.Equal("pendiente", r.GetProperty("estado").GetString());

        var html = await UltimoHtmlPara(correo);
        Assert.Contains("http://localhost:5173/verificar-correo?token=", html, StringComparison.Ordinal);

        // #606: el correo, el celular y el RFC repetidos se dicen en la pantalla; la CURP del representante no cuenta.
        var (repetida, rr) = await Pedir("POST", "/api/v1/cuentas", null, cuerpo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, repetida);
        Assert.Equal(["celular", "correo", "rfc"], rr.GetProperty("campos").EnumerateObject().Select(c => c.Name));
        Assert.Contains("Ya tienes una cuenta", await UltimoHtmlPara(correo), StringComparison.Ordinal);

        var token = Token(html);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token })).Estado);
        await using var c = await Dueno();
        var tipoPersona = await c.ExecuteScalarAsync<string>(
            """
            SELECT p.tipo_persona::text FROM seguridad.usuario u
            JOIN padron.persona p ON p.persona_id = u.persona_id
            WHERE u.correo = @correo::citext
            """, new { correo });
        Assert.Equal("moral", tipoPersona);
    }

    /// <summary>
    /// #606: una CURP ya probada por otra cuenta no abre otra (se dice en la pantalla y a la dueña le llega un aviso),
    /// salvo como representante de una persona moral. Si solo está declarada, se avisa pero sí se registra
    /// (RF-CTA-13: nadie aparta una CURP ajena). Un celular o un RFC que ya tiene otra cuenta detienen el registro, sin correo.
    /// </summary>
    [Fact]
    public async Task Registro_CurpCelularYRfcRepetidos()
    {
        var curp = Escenario.CurpUnica().Valor;
        var rfc = curp[..10] + "AB1";
        var celular = Escenario.CelularUnico();
        var primero = $"{Guid.CreateVersion7():N}@correo.mx";
        object Fisica(string correo, string tel, string? conRfc = null) => new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp,
            rfc = conRfc,
            correo,
            celular = tel,
            contrasena = "una-contrasena-larga",
        };
        var (creada, cuerpo) = await Pedir("POST", "/api/v1/cuentas", null, Fisica(primero, celular, rfc));
        Assert.Equal(HttpStatusCode.Created, creada);
        Assert.False(cuerpo.GetProperty("curp_en_otra_cuenta").GetBoolean());
        async Task<string?> UltimoAsuntoPara(string correo)
        {
            await using var c = await Dueno();
            return await c.ExecuteScalarAsync<string?>(
                "SELECT payload->>'asunto' FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1",
                new { correo });
        }
        var asuntoInicial = await UltimoAsuntoPara(primero);

        // El celular y el RFC repetidos detienen el registro y se dicen en su campo, sin mandar correo a nadie. Otra CURP
        // con los mismos 10 primeros caracteres, para que el RFC le corresponda.
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "luis",
            primer_apellido = "gómez",
            curp = Curp.Completar(curp[..16] + (curp[16] == '0' ? "1" : "0")).Valor,
            rfc,
            correo = $"{Guid.CreateVersion7():N}@correo.mx",
            celular,
            contrasena = "una-contrasena-larga",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal(["celular", "rfc"], r.GetProperty("campos").EnumerateObject().Select(c => c.Name));
        Assert.Equal(asuntoInicial, await UltimoAsuntoPara(primero));

        // Misma CURP, solo declarada, con otro correo y otro celular: se registra, la pantalla lo señala y la otra cuenta recibe aviso.
        var (declarada, rd) = await Pedir("POST", "/api/v1/cuentas", null, Fisica($"{Guid.CreateVersion7():N}@correo.mx", Escenario.CelularUnico()));
        Assert.Equal(HttpStatusCode.Created, declarada);
        Assert.True(rd.GetProperty("curp_en_otra_cuenta").GetBoolean());
        Assert.Contains("Intentaron crear otra cuenta con tu CURP", await UltimoHtmlPara(primero), StringComparison.Ordinal);

        // Ya probada por la primera cuenta: no se crea otra y la pantalla lo dice en la CURP.
        await Escenario.Sql(
            """
            UPDATE padron.persona SET curp = curp_declarada, provisional = false
             WHERE persona_id = (SELECT persona_id FROM seguridad.usuario WHERE correo = @primero::citext)
            """, new { primero });
        var tercero = $"{Guid.CreateVersion7():N}@correo.mx";
        var (probada, rp) = await Pedir("POST", "/api/v1/cuentas", null, Fisica(tercero, Escenario.CelularUnico()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, probada);
        Assert.Equal(["curp"], rp.GetProperty("campos").EnumerateObject().Select(c => c.Name));
        await using (var c = await Dueno())
        {
            Assert.Equal(0L, await c.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario WHERE correo = @tercero::citext", new { tercero }));
        }

        // Como representante de una persona moral, la misma CURP sí se acepta.
        var (moral, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Representada SA",
            rfc = Escenario.RfcMoralUnico(),
            nombre = "ana",
            primer_apellido = "pérez",
            curp,
            correo = $"{Guid.CreateVersion7():N}@empresa.mx",
            celular = Escenario.CelularUnico(),
            contrasena = "una-contrasena-larga",
        });
        Assert.Equal(HttpStatusCode.Created, moral);
    }

    [Fact]
    public async Task Rf_Cta_01_ReportaTodosLosCamposInvalidosJuntos()
    {
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "Ana",
            primer_apellido = "Pérez",
            curp = "NOESCURP",
            correo = "ana@",
            celular = "123",
            contrasena = "corta",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        foreach (var campo in new[] { "curp", "correo", "celular", "contrasena" })
        {
            Assert.Equal(JsonValueKind.String, r.GetProperty("campos").GetProperty(campo).ValueKind);
        }
    }

    [Fact]
    public async Task Rf_Cta_03_LoginSesionActualYLogout()
    {
        var u = await Usuario(Rol.Ciudadano);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("nadie@correo.mx", Clave)).Estado);
        var (estado, cookie) = await Login(u.Correo.ToUpperInvariant(), Clave);
        Assert.Equal(HttpStatusCode.NoContent, estado);
        Assert.NotNull(cookie);

        var (e, yo) = await Pedir("GET", "/api/v1/sesiones/actual", cookie);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal("CIU", yo.GetProperty("rol").GetString());
        Assert.Equal("Prueba Integración", yo.GetProperty("nombre").GetString());
        Assert.Contains(yo.GetProperty("permisos").EnumerateArray(), p => p.GetString() == "predio:ver:propios");
        Assert.False(yo.GetProperty("segundo_factor").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", "/api/v1/sesiones/actual", cookie)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir("GET", "/api/v1/sesiones/actual", cookie)).Estado);
    }

    [Fact]
    public async Task Rf_Cta_03_LaCookieEsIgualALaDeRust()
    {
        var u = await Usuario(Rol.Ciudadano);
        using var http = Cliente();
        var r = await http.PostAsJsonAsync(U("/api/v1/sesiones"), new { correo = u.Correo, contrasena = Clave });
        var cookie = r.Headers.GetValues("Set-Cookie").Single();
        Assert.Matches("^catastro_sesion=[0-9a-f-]{36}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=43200$", cookie);
    }

    private static async Task<bool> Bloqueada(UsuarioId id)
    {
        await using var c = await Dueno();
        return await c.ExecuteScalarAsync<bool>(
            "SELECT coalesce(bloqueado_hasta > now(), false) FROM seguridad.usuario WHERE usuario_id = @id", new { id = id.Valor });
    }

    [Fact]
    public async Task Rf_Cta_06_CincoFallosBloqueanAunqueDespuesAcierte()
    {
        var u = await Usuario(Rol.Ciudadano);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, "otra-contrasena-mala")).Estado);
        }
        Assert.True(await Bloqueada(u.Id));
        // Durante el bloqueo ni la contraseña correcta entra, y la respuesta no dice si acertó.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, Clave)).Estado);
    }

    /// <summary>CES-5 (#206): cinco fallos al mismo tiempo no se pisan entre sí.</summary>
    [Fact]
    public async Task Rf_Cta_06_FallosSimultaneosBloquean()
    {
        var u = await Usuario(Rol.Ciudadano);
        var intentos = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Login(u.Correo, "otra-contrasena-mala")));
        Assert.All(intentos, i => Assert.Equal(HttpStatusCode.Unauthorized, i.Estado));
        Assert.True(await Bloqueada(u.Id));
    }

    /// <summary>
    /// #620: una ráfaga de 30 contraseñas malas evalúa solo 5; las demás ya ven la cuenta bloqueada.
    /// Antes se evaluaban con una lectura vieja: el contador daba varias vueltas y la buena podía entrar en la ráfaga.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_06_RafagaEnParaleloEvaluaSoloCinco()
    {
        var u = await Usuario(Rol.Ciudadano);
        // #817: como dueña de la base; con RLS en la bitácora, la conexión de la app sin usuario no vería nada.
        await using var c = await Dueno();
        Task<long> Cambios() => c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.bitacora WHERE entidad = 'seguridad.usuario' AND entidad_id = @id AND accion = 'UPDATE'",
            new { id = u.Id.Valor.ToString() });
        var antes = await Cambios();
        var intentos = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Login(u.Correo, $"incorrecta-{i}-xxxx")));
        Assert.All(intentos, i => Assert.Equal(HttpStatusCode.Unauthorized, i.Estado));
        Assert.True(await Bloqueada(u.Id));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT intentos_fallidos FROM seguridad.usuario WHERE usuario_id = @id", new { id = u.Id.Valor }));
        Assert.Equal(5L, await Cambios() - antes); // cada fallo evaluado es un UPDATE en la bitácora
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, Clave)).Estado);
    }

    /// <summary>CES-5 (#206): una contraseña demasiado corta también cuenta para el bloqueo.</summary>
    [Fact]
    public async Task Rf_Cta_06_ContrasenaCortaCuentaComoFallo()
    {
        var u = await Usuario(Rol.Ciudadano);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, "corta")).Estado);
        }
        Assert.True(await Bloqueada(u.Id));
    }

    /// <summary>CES-7 (#208): con datos incorrectos, una cuenta bloqueada responde igual que una que no existe.</summary>
    [Fact]
    public async Task Rf_Cta_10_CuentaBloqueadaConDatosMalosRespondeComoInexistente()
    {
        async Task<(HttpStatusCode, string?, string?)> Intento(string correo, string clave)
        {
            var (estado, cuerpo) = await Pedir("POST", "/api/v1/sesiones", null, new { correo, contrasena = clave });
            string? Campo(string nombre) => cuerpo.ValueKind == JsonValueKind.Object && cuerpo.TryGetProperty(nombre, out var v) ? v.GetString() : null;
            return (estado, Campo("title"), Campo("detail"));
        }

        var inexistente = await Intento($"{Guid.CreateVersion7():N}@correo.mx", "otra-contrasena-mala");
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.Item1);

        var admin = await Usuario(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'bloqueada' WHERE usuario_id = @id", new { id = admin.Id.Valor });
        var temporal = await Usuario(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET bloqueado_hasta = now() + interval '15 minutes' WHERE usuario_id = @id", new { id = temporal.Id.Valor });
        var baja = await Usuario(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'baja' WHERE usuario_id = @id", new { id = baja.Id.Valor });

        foreach (var correo in new[] { admin.Correo, temporal.Correo, baja.Correo })
        {
            Assert.Equal(inexistente, await Intento(correo, "otra-contrasena-mala"));
        }
        // Solo quien ya probó la contraseña se entera del bloqueo del administrador.
        Assert.Equal(HttpStatusCode.Forbidden, (await Login(admin.Correo, Clave)).Estado);
    }

    [Fact]
    public async Task Rf_Cta_07_RecuperarCambiaLaClaveYCierraSesiones()
    {
        var u = await Usuario(Rol.Ciudadano);
        var (_, cookie) = await Login(u.Correo, Clave);

        // Mismo 202 exista o no el correo.
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = "nadie@correo.mx" })).Estado);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = u.Correo })).Estado);

        var token = Token(await UltimoHtmlPara(u.Correo));
        const string nueva = "otra-contrasena-nueva";
        // RF-CTA-11: el enlace solo no basta, ni antes de pedir el código ni con uno malo.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Restablecer(token, "000000", nueva)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(u.Correo, Clave)).Estado);
        var codigo = await PedirCodigo(token, u.Correo);
        Assert.Equal(HttpStatusCode.NoContent, (await Restablecer(token, codigo, nueva)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Restablecer(token, codigo, nueva)).Estado);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Pedir("GET", "/api/v1/sesiones/actual", cookie)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, Clave)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(u.Correo, nueva)).Estado);
    }

    private Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Restablecer(string token, string codigo, string contrasena) =>
        Pedir("POST", "/api/v1/cuentas/restablecer", null, new { token, codigo, contrasena });

    private async Task<string> PedirCodigo(string token, string correo)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/restablecer/codigo", null, new { token })).Estado);
        var texto = await Escalar<string>("SELECT payload->>'texto' FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1", correo);
        return System.Text.RegularExpressions.Regex.Match(texto, @"\b\d{6}\b").Value;
    }

    /// <summary>Conexión de la dueña de la base: no pasa por RLS (#812, #817).</summary>
    private static async Task<NpgsqlConnection> Dueno()
    {
        var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        await c.OpenAsync();
        return c;
    }

    private static async Task<T> Escalar<T>(string sql, string correo)
    {
        await using var c = await Dueno();
        return (await c.ExecuteScalarAsync<T>(sql, new { correo }))!;
    }

    private async Task<string> EnlaceRecuperacion(string quien, string correo)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = quien })).Estado);
        return Token(await UltimoHtmlPara(correo));
    }

    /// <summary>Hace como si el último enlace se hubiera pedido hace más de un minuto (RF-CTA-07).</summary>
    private static Task PasarVentanaDeRecuperacion(UsuarioId id) => Escenario.Sql(
        "UPDATE seguridad.token_un_uso SET expira = expira - interval '2 minutes' WHERE usuario_id = @id AND proposito = 'recuperar_password'",
        new { id = id.Valor });

    /// <summary>#622: restablecer también confirma el correo.</summary>
    [Fact]
    public async Task Rf_Cta_04_RestablecerConfirmaElCorreo()
    {
        async Task<string> Registrar()
        {
            var correo = $"{Guid.CreateVersion7():N}@correo.mx";
            Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(Escenario.CurpUnica().Valor, correo))).Estado);
            return correo;
        }
        // #622: la cuenta que nunca confirmó su correo restablece la contraseña y entra.
        var pendiente = await Registrar();
        Assert.Equal(HttpStatusCode.Forbidden, (await Login(pendiente, Clave)).Estado);
        var token = await EnlaceRecuperacion(pendiente, pendiente);
        Assert.Equal(HttpStatusCode.NoContent, (await Restablecer(token, await PedirCodigo(token, pendiente), "otra-contrasena-nueva")).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(pendiente, "otra-contrasena-nueva")).Estado);
    }

    private static object Cuerpo(string curp, string correo, string nombre = "ana", string? celular = null, string contrasena = Clave) => new
    {
        nombre,
        primer_apellido = "pérez",
        curp,
        correo,
        celular = celular ?? Escenario.CelularUnico(),
        contrasena,
    };

    /// <summary>
    /// #621: con dos cuentas en uso que declaran la misma CURP no se adivina cuál es: cada quien entra con su correo. Si la
    /// otra se da de baja, la CURP vuelve a servir.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_10_DosCuentasConLaMismaCurpDeclarada()
    {
        var curp = Escenario.CurpUnica().Valor;
        var (duena, otra) = ($"{Guid.CreateVersion7():N}@correo.mx", $"{Guid.CreateVersion7():N}@correo.mx");
        foreach (var correo in new[] { duena, otra })
        {
            Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(curp, correo))).Estado);
            Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) })).Estado);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(curp, Clave)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(duena, Clave)).Estado);

        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'baja' WHERE correo = @otra::citext", new { otra });
        Assert.Equal(HttpStatusCode.NoContent, (await Login(curp, Clave)).Estado);
        Assert.Equal(64, (await EnlaceRecuperacion(curp, duena)).Length);
    }

    /// <summary>#680: a una cuenta dada de baja, recuperar le manda el enlace de reactivación y no el de contraseña.</summary>
    [Fact]
    public async Task Rf_Cta_07_RecuperarUnaCuentaDeBajaMandaLaReactivacion()
    {
        var u = await Usuario(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET estado = 'baja' WHERE usuario_id = @id", new { id = u.Id.Valor });
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = u.Correo })).Estado);
        Assert.Equal(0, await CorreosDeRecuperacion(u.Correo));
        Assert.Contains("/reactivar-cuenta?token=", await UltimoHtmlPara(u.Correo), StringComparison.Ordinal);
    }

    /// <summary>#767: muchos registros con el correo o la CURP de otra persona le mandan un solo aviso cada 15 minutos.</summary>
    [Fact]
    public async Task Rf_Cta_01_UnAvisoCadaQuinceMinutos()
    {
        var curp = Escenario.CurpUnica().Valor;
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(curp, correo))).Estado);
        Task<long> Correos() => Escalar<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo", correo);
        var antes = await Correos();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(Escenario.CurpUnica().Valor, correo))).Estado);
            Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(curp, $"{Guid.CreateVersion7():N}@correo.mx"))).Estado);
        }
        Assert.Equal(antes + 1, await Correos());
        await Escenario.Sql("UPDATE seguridad.usuario SET aviso_registro_en = aviso_registro_en - interval '16 minutes' WHERE correo = @correo::citext", new { correo });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(Escenario.CurpUnica().Valor, correo))).Estado);
        Assert.Equal(antes + 2, await Correos());
    }

    /// <summary>#872: con sesión y un <c>Origin</c> ajeno, una escritura es 403 y no hace nada; del mismo sitio, procede.</summary>
    [Fact]
    public async Task Rf_Cta_872_EscrituraDeOtroSitioSeRechaza()
    {
        var (http, _) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        async Task<HttpResponseMessage> Salir(string? origen)
        {
            using var req = new HttpRequestMessage(HttpMethod.Delete, U("/api/v1/sesiones/actual"));
            if (origen is not null)
            {
                req.Headers.Add("Origin", origen);
            }
            return await http.SendAsync(req);
        }
        var ajena = await Salir("http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, ajena.StatusCode);
        Assert.Equal("application/problem+json", ajena.Content.Headers.ContentType?.MediaType);
        // La sesión sigue viva: la escritura no llegó a ejecutarse.
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(U("/api/v1/sesiones/actual"))).StatusCode);
        Assert.True((await Salir($"http://{http.BaseAddress!.Authority}")).IsSuccessStatusCode);
    }

    /// <summary>
    /// #767: los inicios de sesión se limitan por IP. Detrás del proxy cuenta la IP de la persona (X-Forwarded-For), no la de
    /// Caddy: una que se pasa no detiene a las demás.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_01_LimitePorIp()
    {
        await using var conProxy = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ComoCaddy>()));
        using var http = conProxy.CreateClient();
        async Task<HttpResponseMessage> Entra(string ip)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, U("/api/v1/sesiones"))
            {
                Content = JsonContent.Create(new { correo = "nadie@correo.mx", contrasena = "corta" }),
            };
            req.Headers.Add("X-Forwarded-For", ip);
            return await http.SendAsync(req);
        }
        for (var i = 0; i < LimitePorIp.MaxIngresos; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Entra("203.0.113.7")).StatusCode);
        }
        var pasada = await Entra("203.0.113.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, pasada.StatusCode);
        Assert.Equal("application/problem+json", pasada.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Entra("203.0.113.8")).StatusCode);
    }

    /// <summary>
    /// #644 (RF-ADM-03): el verificador público se limita por IP; pasado el tope responde 429 sin escribir en
    /// <c>auditoria.verificacion_qr</c>, y otra IP sigue consultando.
    /// </summary>
    [Fact]
    public async Task Rf_Adm_03_VerificadorLimitaPorIp()
    {
        await using var conProxy = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ComoCaddy>()));
        using var http = conProxy.CreateClient();
        var uuid = Guid.CreateVersion7();
        async Task<HttpResponseMessage> Consulta(string ip)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, U($"/api/v1/verificar/{uuid}"));
            req.Headers.Add("X-Forwarded-For", ip);
            return await http.SendAsync(req);
        }
        for (var i = 0; i < LimitePorIp.MaxVerificaciones; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Consulta("203.0.113.44")).StatusCode);
        }
        var pasada = await Consulta("203.0.113.44");
        Assert.Equal(HttpStatusCode.TooManyRequests, pasada.StatusCode);
        Assert.Equal("application/problem+json", pasada.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await Consulta("203.0.113.45")).StatusCode);
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        Assert.Equal(LimitePorIp.MaxVerificaciones + 1L, await c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.verificacion_qr WHERE uuid_consultado = @uuid", new { uuid }));
    }

    /// <summary>La petición llega desde la red de Docker, como con Caddy delante.</summary>
    private sealed class ComoCaddy : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            Microsoft.AspNetCore.Builder.UseExtensions.Use(app, (HttpContext http, RequestDelegate siguiente) =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse("172.18.0.5");
                return siguiente(http);
            });
            next(app);
        };
    }

    /// <summary>#623: nombres ocultos, larguísimos o en dos renglones, un celular con 0 y una contraseña repetida dan 422 en su campo.</summary>
    [Theory]
    [InlineData("\u200B", null, null, "nombre")]
    [InlineData("ana\n<script>", null, null, "nombre")]
    [InlineData("largo", null, null, "nombre")]
    [InlineData("ana", "0000000000", null, "celular")]
    [InlineData("ana", null, "aaaaaaaaaaaa", "contrasena")]
    public async Task Rf_Cta_01_RechazaDatosQueNoSirven(string nombre, string? celular, string? contrasena, string campo)
    {
        var cuerpo = Cuerpo(Escenario.CurpUnica().Valor, $"{Guid.CreateVersion7():N}@correo.mx", nombre == "largo" ? new string('a', 101) : nombre, celular, contrasena ?? Clave);
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, cuerpo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal([campo], r.GetProperty("campos").EnumerateObject().Select(c => c.Name));
    }

    private static async Task<long> CorreosDeRecuperacion(string correo) =>
        await Escalar<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'asunto' LIKE 'Restablece tu contraseña%'", correo);

    /// <summary>RF-CTA-07: diez solicitudes seguidas responden 202 y mandan un solo correo; pasado el minuto, otro.</summary>
    [Fact]
    public async Task Rf_Cta_07_UnEnlacePorMinuto()
    {
        var u = await Usuario(Rol.Ciudadano);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = u.Correo })).Estado);
        }
        Assert.Equal(1, await CorreosDeRecuperacion(u.Correo));

        // Simultáneas tampoco pasan de una.
        var otra = await Usuario(Rol.Ciudadano);
        var estados = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = otra.Correo })));
        Assert.All(estados, e => Assert.Equal(HttpStatusCode.Accepted, e.Estado));
        Assert.Equal(1, await CorreosDeRecuperacion(otra.Correo));

        await PasarVentanaDeRecuperacion(u.Id);
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/recuperar", null, new { correo = u.Correo })).Estado);
        Assert.Equal(2, await CorreosDeRecuperacion(u.Correo));
    }

    /// <summary>RF-CTA-11: al quinto código malo el enlace muere, aunque después llegue el bueno o se pida otro.</summary>
    [Fact]
    public async Task Rf_Cta_11_CincoCodigosMalosMatanElEnlace()
    {
        var u = await Usuario(Rol.Ciudadano);
        var token = await EnlaceRecuperacion(u.Correo, u.Correo);
        var codigo = await PedirCodigo(token, u.Correo);
        var malo = codigo == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++)
        {
            var (e, p) = await Restablecer(token, malo, "otra-contrasena-nueva");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
            Assert.True(p.GetProperty("campos").TryGetProperty("codigo", out _), p.ToString());
        }
        var (e2, p2) = await Restablecer(token, codigo, "otra-contrasena-nueva");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        Assert.True(p2.GetProperty("campos").TryGetProperty("token", out _), p2.ToString());
        Assert.Equal(HttpStatusCode.NoContent, (await Login(u.Correo, Clave)).Estado);
    }

    /// <summary>Hace como si el último código del enlace se hubiera mandado hace más de un minuto (#772).</summary>
    private static Task PasarEsperaDeCodigo(string token) => Escenario.Sql(
        "UPDATE seguridad.token_un_uso SET codigo_enviado_en = codigo_enviado_en - interval '2 minutes' WHERE token_hash = sha256(convert_to(@token, 'UTF8'))",
        new { token });

    private static async Task<long> CodigosEnviados(string correo) =>
        await Escalar<long>("SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'asunto' LIKE 'Tu código%'", correo);

    /// <summary>
    /// RF-CTA-11: tres envíos por enlace con 60 s entre ellos (#772), solo vale el último código y no sirve con otro
    /// enlace. Pedir un enlace nuevo anula el anterior, con todo y su código.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_11_TresEnviosYCodigoLigadoASuEnlace()
    {
        var u = await Usuario(Rol.Ciudadano);
        var token = await EnlaceRecuperacion(u.Correo, u.Correo);
        await PedirCodigo(token, u.Correo);
        for (var i = 0; i < 2; i++)
        {
            await PasarEsperaDeCodigo(token);
            await PedirCodigo(token, u.Correo);
        }
        Assert.Equal(3, await CodigosEnviados(u.Correo));
        var codigo = System.Text.RegularExpressions.Regex.Match(
            await Escalar<string>("SELECT payload->>'texto' FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo ORDER BY trabajo_id DESC LIMIT 1", u.Correo),
            @"\b\d{6}\b").Value;
        // El cuarto ya no sale, y la respuesta lo dice.
        await PasarEsperaDeCodigo(token);
        var (agotado, problema) = await Pedir("POST", "/api/v1/cuentas/restablecer/codigo", null, new { token });
        Assert.Equal(HttpStatusCode.Conflict, agotado);
        Assert.Contains("Pide un enlace nuevo", problema.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(3, await CodigosEnviados(u.Correo));

        await PasarVentanaDeRecuperacion(u.Id);
        var otro = await EnlaceRecuperacion(u.Correo, u.Correo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Restablecer(otro, codigo, "otra-contrasena-nueva")).Estado);
        // #772: el enlace nuevo anuló el anterior: su código ya no sirve y tampoco manda otro.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Restablecer(token, codigo, "otra-contrasena-nueva")).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas/restablecer/codigo", null, new { token })).Estado);
        var nuevo = await PedirCodigo(otro, u.Correo);
        Assert.Equal(HttpStatusCode.NoContent, (await Restablecer(otro, nuevo, "otra-contrasena-nueva")).Estado);
        // Un enlace que no existe dice que no sirve y no manda nada.
        var (noExiste, p) = await Pedir("POST", "/api/v1/cuentas/restablecer/codigo", null, new { token = "no-existe" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noExiste);
        Assert.True(p.GetProperty("campos").TryGetProperty("token", out _), p.ToString());
    }

    /// <summary>#772: un doble clic (o cinco a la vez) en «Enviar código» manda un solo código y dice cuánto esperar.</summary>
    [Fact]
    public async Task Rf_Cta_11_ClicsSeguidosMandanUnSoloCodigo()
    {
        var u = await Usuario(Rol.Ciudadano);
        var token = await EnlaceRecuperacion(u.Correo, u.Correo);
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Pedir("POST", "/api/v1/cuentas/restablecer/codigo", null, new { token })));
        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.Accepted, r.Estado));
        Assert.Equal(1, respuestas.Count(r => r.Cuerpo.GetProperty("enviado").GetBoolean()));
        Assert.All(respuestas, r => Assert.InRange(r.Cuerpo.GetProperty("espera_segundos").GetInt32(), 1, 60));
        Assert.Equal(1, await CodigosEnviados(u.Correo));

        // Pasado el minuto, sí sale otro.
        await PasarEsperaDeCodigo(token);
        await PedirCodigo(token, u.Correo);
        Assert.Equal(2, await CodigosEnviados(u.Correo));
    }

    /// <summary>
    /// #772: reenviar la verificación anula el enlace anterior. Ya verificada la cuenta, el enlace viejo dice que el correo
    /// ya está confirmado (#681), sin cambiar nada.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_04_ReenviarAnulaElEnlaceAnterior()
    {
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp = Escenario.CurpUnica().Valor, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
        var viejo = Token(await UltimoHtmlPara(correo));
        await Escenario.Sql("UPDATE seguridad.token_un_uso SET expira = expira - interval '5 minutes' WHERE usuario_id = (SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext)", new { correo });
        Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reenviar-verificacion", null, new { correo })).Estado);
        var nuevo = Token(await UltimoHtmlPara(correo));
        Assert.NotEqual(viejo, nuevo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = viejo })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Login(correo, Clave)).Estado); // sigue sin verificar
        var (ok, cuerpo) = await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = nuevo });
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.False(cuerpo.GetProperty("ya_verificado").GetBoolean());
        var (despues, otra) = await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = viejo });
        Assert.Equal(HttpStatusCode.OK, despues);
        Assert.True(otra.GetProperty("ya_verificado").GetBoolean());
    }

    /// <summary>RF-CTA-10: se entra y se recupera con CURP o RFC; el enlace llega al correo de la cuenta.</summary>
    [Fact]
    public async Task Rf_Cta_10_CurpORfcIdentificanLaCuenta()
    {
        var u = await Usuario(Rol.Ciudadano);
        var curp = await Escalar<string>("SELECT p.curp::text FROM padron.persona p JOIN seguridad.usuario u USING (persona_id) WHERE u.correo = @correo::citext", u.Correo);
        Assert.Equal(HttpStatusCode.NoContent, (await Login($" {curp.ToLowerInvariant()} ", Clave)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(curp, "otra-contrasena-mala")).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(Escenario.CurpUnica().Valor, Clave)).Estado); // no existe
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("no soy nada", Clave)).Estado);
        Assert.Equal(64, (await EnlaceRecuperacion(curp, u.Correo)).Length);

        // Persona moral: su RFC. La CURP del representante no abre la cuenta de la empresa.
        var (correo, rfc, rep) = ($"{Guid.CreateVersion7():N}@empresa.mx", Escenario.RfcMoralUnico(), Escenario.CurpUnica().Valor);
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Acceso SA",
            nombre = "luis",
            primer_apellido = "mora",
            curp = rep,
            rfc,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(rfc, Clave)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(rep, Clave)).Estado);
    }

    /// <summary>#606: un RFC que ya tiene otra cuenta detiene el registro (422 en el RFC) y no cambia a la otra persona.</summary>
    [Fact]
    public async Task Rf_Cta_01_RfcRepetidoNoCreaOtraCuenta()
    {
        var curp = Escenario.CurpUnica().Valor;
        var rfc = curp[..10] + "AB1";
        object Cuerpo(string c) => new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = c,
            rfc,
            correo = $"{Guid.CreateVersion7():N}@correo.mx",
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        };
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(curp))).Estado);
        // Otra CURP con los mismos 10 primeros: el RFC le corresponde, pero ya es de alguien más.
        var otra = Curp.Completar(curp[..16] + (curp[16] == '0' ? "1" : "0")).Valor;
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, Cuerpo(otra));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal(["rfc"], r.GetProperty("campos").EnumerateObject().Select(x => x.Name));
        await using var c = await Dueno();
        Assert.Equal(0L, await c.ExecuteScalarAsync<long>("SELECT count(*) FROM padron.persona WHERE curp = @otra", new { otra }));
    }

    /// <summary>RF-CTA-13/16: quien ya está en el padrón crea su cuenta sin cambiar sus datos y no ve nada hasta que validan su identidad.</summary>
    [Fact]
    public async Task Rf_Cta_13_CuentaDeQuienYaEstaEnElPadron()
    {
        var curp = Escenario.CurpUnica().Valor;
        var folio = $"F{Guid.CreateVersion7():N}".ToUpperInvariant();
        await Escenario.Sql("INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp) VALUES ('fisica', 'JOSÉ', 'PÉREZ', 'LUNA', @curp)", new { curp });
        await using var c = await Dueno();
        var persona = await c.ExecuteScalarAsync<long>("SELECT persona_id FROM padron.persona WHERE curp = @curp", new { curp });
        var (predio, uuid) = await Escenario.Predio(new PersonaId(persona));
        await Escenario.AsignarClave(predio);
        await Escenario.Sql("INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, folio_recibo, importe_base, pagado) VALUES (@predio, 2026, 1, @folio, 100, 100)", new { predio, folio });
        object Cuerpo(string nombre, string correo) => new
        {
            nombre,
            primer_apellido = "perez",
            segundo_apellido = "luna",
            curp,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        };

        // Alguien se adelanta con esos datos y su propio correo: responde igual, recibe el mismo correo y no aparta nada.
        var ajeno = $"{Guid.CreateVersion7():N}@correo.mx";
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, Cuerpo("Pedro", ajeno))).Estado);
        var verificacionAjena = await UltimoHtmlPara(ajeno);
        Assert.Contains("verificar-correo?token=", verificacionAjena, StringComparison.Ordinal);
        Assert.Equal(0L, await c.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario WHERE persona_id = @persona", new { persona }));

        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        // #606: la CURP solo está declarada por el otro: se registra, la pantalla lo señala y al otro le llega un aviso.
        var (creada, cuerpoJose) = await Pedir("POST", "/api/v1/cuentas", null, Cuerpo("Jose", correo));
        Assert.Equal(HttpStatusCode.Created, creada);
        Assert.True(cuerpoJose.GetProperty("curp_en_otra_cuenta").GetBoolean());
        Assert.Contains("Intentaron crear otra cuenta con tu CURP", await UltimoHtmlPara(ajeno), StringComparison.Ordinal);
        Assert.Equal("JOSÉ", await c.ExecuteScalarAsync<string>("SELECT nombres FROM padron.persona WHERE persona_id = @persona", new { persona }));
        // Otro enlace: hay espera entre dos, y después sí llega uno nuevo. Siempre 202.
        async Task<long> Enlaces() => await c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM seguridad.token_un_uso t JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext AND t.proposito = 'verificar_correo'", new { correo });
        foreach (var x in new[] { correo, "nadie@correo.mx", "mal" })
        {
            Assert.Equal(HttpStatusCode.Accepted, (await Pedir("POST", "/api/v1/cuentas/reenviar-verificacion", null, new { correo = x })).Estado);
        }
        Assert.Equal(1L, await Enlaces());
        await Escenario.Sql("UPDATE seguridad.token_un_uso SET expira = expira - interval '5 minutes' WHERE usuario_id = (SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext)", new { correo });
        await Pedir("POST", "/api/v1/cuentas/reenviar-verificacion", null, new { correo });
        Assert.Equal(2L, await Enlaces());
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) })).Estado);

        // Entra, pero no ve su predio ni lo vincula con el folio hasta que un Gestor valide su identidad (RF-CTA-16).
        var usuario = new UsuarioId(await c.ExecuteScalarAsync<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext", new { correo }));
        var cookie = $"catastro_sesion={await Escenario.Sesion(usuario, Rol.Ciudadano)}";
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("GET", $"/api/v1/predios/{uuid}", cookie)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/predios/vincular", cookie, new { curp, folio_recibo = folio })).Estado);
        // Lo que hace la validación del Gestor (seguridad.probar_identidad): la cuenta se une a su persona del padrón.
        await Escenario.Sql("UPDATE seguridad.usuario SET persona_id = @persona, identidad_probada = true WHERE usuario_id = @u", new { persona, u = usuario.Valor });
        Assert.Equal(HttpStatusCode.OK, (await Pedir("GET", $"/api/v1/predios/{uuid}", cookie)).Estado);
        Assert.Equal((true, persona), await c.QuerySingleAsync<(bool, long)>("SELECT identidad_probada, persona_id FROM seguridad.usuario WHERE usuario_id = @u", new { u = usuario.Valor }));

        // El que se adelantó, aun con CURP y folio, ya no puede tomar esa identidad ni ve el predio.
        await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(verificacionAjena) });
        var otro = new UsuarioId(await c.ExecuteScalarAsync<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @ajeno::citext", new { ajeno }));
        var cookieAjena = $"catastro_sesion={await Escenario.Sesion(otro, Rol.Ciudadano)}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/predios/vincular", cookieAjena, new { curp, folio_recibo = folio })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("GET", $"/api/v1/predios/{uuid}", cookieAjena)).Estado);

        // Con la CURP se entra a la cuenta que la probó.
        Assert.Equal(HttpStatusCode.NoContent, (await Login(curp, Clave)).Estado);
    }

    private string CodigoActual(string secreto) => CodigoEn(secreto, 0);

    /// <summary>Código del paso actual (el de <see cref="FijarReloj"/>) + <paramref name="desfase"/>; la ventana acepta ±1.</summary>
    private string CodigoEn(string secreto, int desfase) =>
        Totp.Codigo(Base32.Decodificar(secreto), (horaFija ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() / 30 + desfase);

    private static async Task<int> IntentosFallidos(UsuarioId id) =>
        await Escenario.Escalar<int>("SELECT intentos_fallidos FROM seguridad.usuario WHERE usuario_id = @id", new { id = id.Valor });

    private async Task<bool> SegundoFactor(string cookie) =>
        (await Pedir("GET", "/api/v1/sesiones/actual", cookie)).Cuerpo.GetProperty("segundo_factor").GetBoolean();

    private async Task<int?> CodigosRestantes(string cookie) =>
        (await Pedir("GET", "/api/v1/sesiones/actual", cookie)).Cuerpo.GetProperty("codigos_recuperacion") is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : null;

    private static string[] Codigos(JsonElement cuerpo) => [.. cuerpo.GetProperty("codigos").EnumerateArray().Select(c => c.GetString()!)];

    /// <summary>
    /// RF-CTA-15 (#889): al activar la app autenticadora nacen 10 códigos de recuperación de un solo uso. Con uno se
    /// entra sin la app (queda en la bitácora y llega un correo), el mismo no sirve dos veces, los fallos suman al
    /// bloqueo, regenerar invalida los anteriores y quitar la app propia se lleva los códigos. En la base solo hay huellas.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_15_CodigosDeRecuperacion()
    {
        FijarReloj();
        var u = await Usuario(Rol.Director);
        var (_, cookie) = await Login(u.Correo, Clave);
        Assert.Null(await CodigosRestantes(cookie!));
        var secreto = (await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie)).Cuerpo.GetProperty("secreto").GetString()!;
        var (e, alta) = await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = CodigoActual(secreto) });
        Assert.Equal(HttpStatusCode.OK, e);
        var codigos = Codigos(alta);
        Assert.Equal(10, codigos.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(10, await CodigosRestantes(cookie!));

        // Solo huellas: ni la tabla ni la bitácora tienen el código.
        Assert.Equal(10L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM seguridad.codigo_recuperacion WHERE usuario_id = @id AND length(codigo_hash) = 32", new { id = u.Id.Valor }));
        foreach (var c in codigos)
        {
            Assert.Equal(0L, await Escenario.Escalar<long>(
                """
                SELECT (SELECT count(*) FROM seguridad.codigo_recuperacion WHERE codigo_hash IN (convert_to(@c, 'UTF8'), convert_to(@n, 'UTF8')))
                     + (SELECT count(*) FROM auditoria.bitacora WHERE valor_nuevo::text LIKE '%' || @n || '%' OR valor_nuevo::text LIKE '%' || @c || '%')
                """, new { c, n = c.Replace("-", "", StringComparison.Ordinal) }));
        }

        // Sesión nueva sin la app: un código de recuperación (como sea que se teclee) eleva la sesión.
        var (_, otra) = await Login(u.Correo, Clave);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", otra, new { codigo = $" {codigos[0].ToLowerInvariant()} " })).Estado);
        Assert.True(await SegundoFactor(otra!));
        Assert.Equal(9, await CodigosRestantes(otra!));
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.bitacora WHERE accion = 'USAR_CODIGO_RECUPERACION' AND entidad_id = @id AND valor_nuevo->>'restantes' = '9'",
            new { id = u.Id.Valor.ToString(CultureInfo.InvariantCulture) }));
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'asunto' LIKE 'Entraste con un código de recuperación%'",
            new { correo = u.Correo }));

        // El mismo código no sirve otra vez, ni uno inventado; los dos cuentan para el bloqueo.
        var (_, tercera) = await Login(u.Correo, Clave);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = codigos[0] })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = "ZZZZ-ZZZZ" })).Estado);
        Assert.Equal(2, await IntentosFallidos(u.Id));

        // Regenerar (con el segundo factor reciente de «otra») invalida los anteriores, usados o no.
        var (er, regenerados) = await Pedir("POST", "/api/v1/sesiones/actual/codigos-recuperacion", otra);
        Assert.Equal(HttpStatusCode.OK, er);
        var nuevos = Codigos(regenerados);
        Assert.Empty(nuevos.Intersect(codigos, StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = codigos[1] })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = nuevos[0] })).Estado);
        Assert.Equal(0, await IntentosFallidos(u.Id));

        // Sin segundo factor reciente no se regenera ni se quita la app.
        var (_, sinElevar) = await Login(u.Correo, Clave);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/sesiones/actual/codigos-recuperacion", sinElevar)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("DELETE", "/api/v1/sesiones/actual/totp", sinElevar)).Estado);

        // Quitar la app propia se lleva los códigos; luego se puede configurar otra vez.
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", "/api/v1/sesiones/actual/totp", tercera)).Estado);
        Assert.Null(await CodigosRestantes(tercera!));
        Assert.Equal(0L, await Escenario.Escalar<long>("SELECT count(*) FROM seguridad.codigo_recuperacion WHERE usuario_id = @id", new { id = u.Id.Valor }));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/sesiones/actual/codigos-recuperacion", tercera)).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("POST", "/api/v1/sesiones/actual/totp", tercera)).Estado);
    }

    [Fact]
    public async Task Rf_Cta_08_EnrolaVerificaYBloquea()
    {
        FijarReloj();
        var u = await Usuario(Rol.Director);
        var (_, cookie) = await Login(u.Correo, Clave);
        Assert.False(await SegundoFactor(cookie!));

        // Enrolar: secreto → código malo 422 → código bueno 204 y sesión con segundo factor.
        var (e, nuevo) = await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie);
        Assert.Equal(HttpStatusCode.OK, e);
        var secreto = nuevo.GetProperty("secreto").GetString()!;
        Assert.StartsWith("otpauth://totp/", nuevo.GetProperty("uri").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("iVBORw0KGgo", nuevo.GetProperty("qr_png").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = "000000" })).Estado);
        Assert.Equal(HttpStatusCode.OK, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = CodigoActual(secreto) })).Estado);
        Assert.True(await SegundoFactor(cookie!));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie)).Estado);

        // Sesión nueva: sin segundo factor hasta dar el código. El del enrolamiento ya se usó;
        // el del paso siguiente (dentro de la ventana de ±1) sí entra.
        var (_, otra) = await Login(u.Correo, Clave);
        Assert.False(await SegundoFactor(otra!));
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", otra, new { codigo = CodigoEn(secreto, 1) })).Estado);
        Assert.True(await SegundoFactor(otra!));

        // Cinco códigos malos bloquean, aunque luego llegue uno bueno.
        var (_, tercera) = await Login(u.Correo, Clave);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = "000000" })).Estado);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = CodigoActual(secreto) })).Estado);
        // RF-CTA-06: el Administrador ve en «Accesos» el código que bloqueó la cuenta, y solo ese.
        Assert.Equal(1L, await Escenario.Escalar<long>(
            "SELECT count(*) FROM seguridad.intento_acceso WHERE usuario_id = @id AND motivo = 'se_bloqueo'", new { id = u.Id.Valor }));
    }

    /// <summary>
    /// RF-CTA-08: firmar, autorizar, cambiar roles y cancelar recibos piden un segundo factor de los
    /// últimos 30 minutos; lo demás sigue con el de la sesión. Sin el permiso, manda el 403 de siempre.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_08_OperacionSensiblePideSegundoFactorReciente()
    {
        static async Task<(UsuarioId Id, string Cookie)> Con(Rol rol, int minutos)
        {
            var u = await Escenario.Usuario(rol);
            var sesion = await Escenario.Escalar<Guid>(
                "INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@u, now() + interval '8 hours', now() - make_interval(mins => @minutos)) RETURNING sesion_id",
                new { u = u.Valor, minutos });
            return (u, $"catastro_sesion={sesion}");
        }
        static string Tipo(JsonElement cuerpo) => cuerpo.GetProperty("type").GetString()!;

        var (_, dirVencido) = await Con(Rol.Director, 31);
        var (_, dirReciente) = await Con(Rol.Director, 5);
        var (_, admVencido) = await Con(Rol.Administrador, 31);
        var (_, ciudadano) = await Con(Rol.Ciudadano, 31);
        var otro = await Escenario.Usuario(Rol.Gestor);

        // Con el segundo factor vencido, las operaciones sensibles piden confirmarlo otra vez.
        foreach (var (cookie, metodo, ruta, cuerpo) in new (string, string, string, object?)[]
        {
            (dirVencido, "POST", "/api/v1/tramites/CAT-2026-000000/firmar", null),
            (dirVencido, "POST", "/api/v1/recibos-oficiales/NOEXISTE/cancelar", new { autoriza = true, motivo = "Prueba de segundo factor" }),
            (admVencido, "PUT", $"/api/v1/usuarios/{otro.Valor}/rol", new { rol = "DIR" }),
        })
        {
            var (estado, problema) = await Pedir(metodo, ruta, cookie, cuerpo);
            Assert.Equal(HttpStatusCode.Forbidden, estado);
            Assert.Equal("segundo-factor-reciente", Tipo(problema));
        }

        // Lo que no es sensible sigue funcionando con el segundo factor de la sesión.
        Assert.Equal(HttpStatusCode.OK, (await Pedir("GET", "/api/v1/usuarios", admVencido)).Estado);
        var (_, yo) = await Pedir("GET", "/api/v1/sesiones/actual", dirVencido);
        Assert.False(yo.GetProperty("elevada").GetBoolean());
        Assert.True(yo.GetProperty("segundo_factor").GetBoolean());

        // Con el segundo factor reciente pasa la guarda (el folio no existe: ya no es 403).
        Assert.NotEqual(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/tramites/CAT-2026-000000/firmar", dirReciente)).Estado);

        // Sin el permiso, el 403 es el de siempre: no se le pide confirmar nada.
        var (sinPermiso, p) = await Pedir("POST", "/api/v1/tramites/CAT-2026-000000/firmar", ciudadano);
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso);
        Assert.Equal("prohibido", Tipo(p));
    }

    /// <summary>RF-CTA-08: un código TOTP vale una sola vez, aunque siga dentro de su ventana de 30 s.</summary>
    [Fact]
    public async Task Rf_Cta_08_ElMismoCodigoEntraUnaSolaVez()
    {
        FijarReloj();
        var u = await Usuario(Rol.Director);
        var (_, cookie) = await Login(u.Correo, Clave);
        var secreto = (await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie)).Cuerpo.GetProperty("secreto").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = CodigoEn(secreto, -1) })).Estado);

        // El código del enrolamiento no sirve para verificar otra sesión.
        var (_, otra) = await Login(u.Correo, Clave);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", otra, new { codigo = CodigoEn(secreto, -1) })).Estado);
        Assert.False(await SegundoFactor(otra!));

        // Uno nuevo entra; repetido en otra sesión ya no, ni uno de un paso anterior, y cuenta como fallo.
        var usado = CodigoEn(secreto, 1);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", otra, new { codigo = usado })).Estado);
        var (_, tercera) = await Login(u.Correo, Clave);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = usado })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", tercera, new { codigo = CodigoActual(secreto) })).Estado);
        Assert.False(await SegundoFactor(tercera!));
        Assert.Equal(2, await IntentosFallidos(u.Id));
    }

    /// <summary>RF-CTA-08: dos peticiones simultáneas con el mismo código: solo una eleva su sesión.</summary>
    [Fact]
    public async Task Rf_Cta_08_CodigoSimultaneoEntraUnaVez()
    {
        FijarReloj();
        var u = await Usuario(Rol.Director);
        var (_, cookie) = await Login(u.Correo, Clave);
        var secreto = (await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie)).Cuerpo.GetProperty("secreto").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = CodigoEn(secreto, -1) })).Estado);

        var (_, a) = await Login(u.Correo, Clave);
        var (_, b) = await Login(u.Correo, Clave);
        var codigo = CodigoEn(secreto, 1);
        var estados = await Task.WhenAll(
            Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", a, new { codigo }),
            Pedir("POST", "/api/v1/sesiones/actual/segundo-factor", b, new { codigo }));
        Assert.Equal(1, estados.Count(e => e.Estado == HttpStatusCode.NoContent));
        Assert.Equal(1, estados.Count(e => e.Estado == HttpStatusCode.UnprocessableEntity));
    }

    /// <summary>RF-CTA-08: los códigos malos al enrolar suman al bloqueo de 5, igual que en el ingreso.</summary>
    [Fact]
    public async Task Rf_Cta_08_CincoFallosAlEnrolarBloquean()
    {
        FijarReloj();
        var u = await Usuario(Rol.Director);
        var (_, cookie) = await Login(u.Correo, Clave);
        var secreto = (await Pedir("POST", "/api/v1/sesiones/actual/totp", cookie)).Cuerpo.GetProperty("secreto").GetString()!;
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = "000000" })).Estado);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("PUT", "/api/v1/sesiones/actual/totp", cookie, new { secreto, codigo = CodigoActual(secreto) })).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Correo, Clave)).Estado);
    }

    /// <summary>Portada de sesion.rs: permisos por rol, segundo factor del personal y 401 sin sesión vigente.</summary>
    [Fact]
    public async Task PermisosPorRolY401SinSesion()
    {
        async Task<Guid> SesionCon(Rol rol, string expira, bool mfa)
        {
            var u = await Escenario.Usuario(rol);
            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
            return await c.ExecuteScalarAsync<Guid>(
                $"INSERT INTO seguridad.sesion (usuario_id, expira, mfa_en) VALUES (@u, now() + interval '{expira}', {(mfa ? "now()" : "NULL")}) RETURNING sesion_id",
                new { u = u.Valor });
        }
        async Task<int> Firmar(Guid? sesion)
        {
            var http = new DefaultHttpContext { RequestServices = api.Services };
            if (sesion is { } s)
            {
                http.Request.Headers.Cookie = $"otra=1; {Catastro.Api.Sesiones.Sesion.Cookie}={s}";
            }
            try
            {
                _ = (await Catastro.Api.Sesiones.Sesion.BindAsync(http))!.Exigir("cedula:firmar:todos");
                return 200;
            }
            catch (Exception e) when (e is NoAutenticado or Prohibido)
            {
                return Problemas.De(e).Status;
            }
        }

        var director = await SesionCon(Rol.Director, "1 hour", true);
        Assert.Equal(200, await Firmar(director));
        Assert.Equal(403, await Firmar(await SesionCon(Rol.Gestor, "1 hour", true)));
        Assert.Equal(403, await Firmar(await SesionCon(Rol.Director, "1 hour", false)));
        Assert.Equal(401, await Firmar(await SesionCon(Rol.Director, "-1 minute", true)));
        Assert.Equal(401, await Firmar(Guid.CreateVersion7()));
        Assert.Equal(401, await Firmar(null));
    }

    /// <summary>El registro es anónimo: la CURP del representante no está probada y no puede cambiar a quien ya está en el padrón.</summary>
    [Fact]
    public async Task Rf_Cta_02_RegistroMoralNoCambiaAlRepresentanteDelPadron()
    {
        var curp = Escenario.CurpUnica().Valor;
        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var repId = await c.ExecuteScalarAsync<long>(
            """
            INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, curp)
            VALUES ('fisica', 'MARÍA', 'LÓPEZ', 'RUIZ', @curp) RETURNING persona_id
            """,
            new { curp });
        var rfc = $"ZZ{(char)('A' + Random.Shared.Next(26))}990101{Random.Shared.Next(1000):D3}";

        var (estado, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Intrusa SA de CV",
            nombre = "otra",
            primer_apellido = "persona",
            curp,
            rfc,
            correo = $"{Guid.CreateVersion7():N}@correo.mx",
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.Created, estado);

        var rep = await c.QuerySingleAsync<(string, string, string?)>(
            "SELECT nombres, apellido_paterno, apellido_materno FROM padron.persona WHERE persona_id = @repId", new { repId });
        Assert.Equal(("MARÍA", "LÓPEZ", "RUIZ"), rep);
        Assert.Equal(0L, await c.ExecuteScalarAsync<long>("SELECT count(*) FROM padron.persona WHERE rfc = @rfc", new { rfc }));
        Assert.Equal("MOR", await c.ExecuteScalarAsync<string>(
            "SELECT r.clave::text FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) JOIN padron.persona p USING (persona_id) WHERE p.rfc_declarado = @rfc", new { rfc }));
    }

    private static string SujetoEfirma(string? rfc) =>
        rfc is null ? "CN=CATASTRO DEMO" : $"CN=CATASTRO DEMO, SERIALNUMBER={rfc}";

    private static byte[] CertificadoRsa(RSA rsa, string? rfc = null)
    {
        var req = new CertificateRequest(SujetoEfirma(rfc), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        return cert.Export(X509ContentType.Cert);
    }

    private static byte[] CertificadoEcdsa(ECDsa ecdsa, HashAlgorithmName hash, string? rfc = null)
    {
        var req = new CertificateRequest(SujetoEfirma(rfc), ecdsa, hash);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        return cert.Export(X509ContentType.Cert);
    }

    private static byte[] FirmaRsa(RSA rsa, byte[] reto) =>
        rsa.SignData(reto, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    private static byte[] FirmaEcdsa(ECDsa ecdsa, byte[] reto, HashAlgorithmName hash) =>
        ecdsa.SignData(reto, hash, DSASignatureFormat.Rfc3279DerSequence);

    private async Task<(string Id, byte[] Reto)> RetoEfirma(string cookie)
    {
        var (estado, cuerpo) = await Pedir("POST", "/api/v1/sesiones/actual/efirma/reto", cookie);
        Assert.Equal(HttpStatusCode.OK, estado);
        return (
            cuerpo.GetProperty("reto_id").GetString()!,
            Convert.FromBase64String(cuerpo.GetProperty("reto").GetString()!));
    }

    private Task<(HttpStatusCode Estado, JsonElement Cuerpo)> EnviarEfirma(string cookie, string retoId, byte[] certDer, byte[] firma) =>
        Pedir("POST", "/api/v1/sesiones/actual/efirma", cookie, new
        {
            reto_id = retoId,
            certificado_der = Convert.ToBase64String(certDer),
            firma = Convert.ToBase64String(firma),
        });

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> ConfirmarEfirma(string cookie, byte[] certDer, Func<byte[], byte[]> firmar)
    {
        var (id, reto) = await RetoEfirma(cookie);
        return await EnviarEfirma(cookie, id, certDer, firmar(reto));
    }

    private static Task DarRfc(UsuarioId id, string rfc) =>
        Escenario.Sql(
            """
            UPDATE padron.persona
               SET rfc = @rfc
             WHERE persona_id = (SELECT persona_id FROM seguridad.usuario WHERE usuario_id = @id)
            """,
            new { id = id.Valor, rfc });

    private static Task<long> CertificadosDe(UsuarioId id) =>
        Escenario.Escalar<long>("SELECT count(*) FROM seguridad.efirma_personal WHERE usuario_id = @id", new { id = id.Valor });

    /// <summary>RF-46: la misma e.firma no puede vincularse a otra cuenta.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_RechazaCertificadoVinculadoAOtraCuenta()
    {
        var a = await Escenario.Usuario(Rol.Administrador);
        var b = await Escenario.Usuario(Rol.Administrador);
        var cookieA = $"catastro_sesion={await Escenario.Sesion(a, Rol.Administrador)}";
        var cookieB = $"catastro_sesion={await Escenario.Sesion(b, Rol.Administrador)}";

        using var rsa = RSA.Create(2048);
        var certDer = CertificadoRsa(rsa);

        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(cookieA, certDer, r => FirmaRsa(rsa, r))).Estado);

        var (estado, cuerpo) = await ConfirmarEfirma(cookieB, certDer, r => FirmaRsa(rsa, r));
        Assert.Equal(HttpStatusCode.Conflict, estado);
        Assert.Equal("Esta e.firma ya está vinculada a otra cuenta.", cuerpo.GetProperty("detail").GetString());
    }

    /// <summary>RF-46: el primer registro de e.firma exige una sesión con TOTP; después e.firma es alternativa de login.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_PrimerRegistroExigeTotpYDespuesEntraSinTotp()
    {
        var (u, correo) = await Usuario(Rol.Director);
        using var rsa = RSA.Create(2048);
        var certDer = CertificadoRsa(rsa);

        var (_, cookie) = await Login(correo, Clave);
        Assert.False(await SegundoFactor(cookie!));
        var (id, reto) = await RetoEfirma(cookie!);
        var (sinTotp, cuerpo) = await EnviarEfirma(cookie!, id, certDer, FirmaRsa(rsa, reto));
        Assert.Equal(HttpStatusCode.Forbidden, sinTotp);
        Assert.Contains("TOTP", cuerpo.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(0L, await CertificadosDe(u));

        var cookieMfa = $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(cookieMfa, certDer, r => FirmaRsa(rsa, r))).Estado);
        Assert.Equal(1L, await CertificadosDe(u));

        var (_, otra) = await Login(correo, Clave);
        Assert.False(await SegundoFactor(otra!));
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(otra!, certDer, r => FirmaRsa(rsa, r))).Estado);
        Assert.True(await SegundoFactor(otra!));
    }

    /// <summary>RF-CTA-06: cuatro fallos se limpian con el acierto; el quinto bloquea.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_ExitoLimpiaIntentosYCincoFallosBloquean()
    {
        var u = await Escenario.Usuario(Rol.Director);
        var cookie = $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";
        using var rsa = RSA.Create(2048);
        using var otra = RSA.Create(2048);
        var certDer = CertificadoRsa(rsa);

        for (var i = 0; i < 4; i++)
        {
            var (id, reto) = await RetoEfirma(cookie);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EnviarEfirma(cookie, id, certDer, FirmaRsa(otra, reto))).Estado);
        }
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(cookie, certDer, r => FirmaRsa(rsa, r))).Estado);
        Assert.True(await Escenario.Escalar<bool>(
            "SELECT intentos_fallidos = 0 AND bloqueado_hasta IS NULL FROM seguridad.usuario WHERE usuario_id = @id",
            new { id = u.Valor }));

        for (var i = 0; i < 5; i++)
        {
            var (id, reto) = await RetoEfirma(cookie);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EnviarEfirma(cookie, id, certDer, FirmaRsa(otra, reto))).Estado);
        }
        var (bloqueado, cuerpo) = await ConfirmarEfirma(cookie, certDer, r => FirmaRsa(rsa, r));
        Assert.Equal(HttpStatusCode.Forbidden, bloqueado);
        Assert.Contains("bloqueada temporalmente", cuerpo.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    /// <summary>RF-46: si la cuenta tiene RFC, el certificado debe traerlo y coincidir.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_ExigeRfcDelCertificado()
    {
        async Task<string> CookieMfa(UsuarioId u) => $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";

        var conRfc = await Escenario.Usuario(Rol.Director);
        var rfc = Escenario.RfcMoralUnico();
        await DarRfc(conRfc, rfc);
        using var rsa = RSA.Create(2048);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(
            await CookieMfa(conRfc), CertificadoRsa(rsa, rfc), r => FirmaRsa(rsa, r))).Estado);

        var distinto = await Escenario.Usuario(Rol.Director);
        await DarRfc(distinto, Escenario.RfcMoralUnico());
        using var rsa2 = RSA.Create(2048);
        var (malRfc, _) = await ConfirmarEfirma(
            await CookieMfa(distinto), CertificadoRsa(rsa2, Escenario.RfcMoralUnico()), r => FirmaRsa(rsa2, r));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, malRfc);
        Assert.Equal(0L, await CertificadosDe(distinto));

        var sinRfc = await Escenario.Usuario(Rol.Director);
        await DarRfc(sinRfc, Escenario.RfcMoralUnico());
        using var rsa3 = RSA.Create(2048);
        var (sinRfcCert, _) = await ConfirmarEfirma(
            await CookieMfa(sinRfc), CertificadoRsa(rsa3), r => FirmaRsa(rsa3, r));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinRfcCert);
        Assert.Equal(0L, await CertificadosDe(sinRfc));
    }

    /// <summary>RF-46: un .cer ilegible cuenta como fallo y responde 422, nunca 500.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_RechazaCertificadoIlegible()
    {
        var u = await Escenario.Usuario(Rol.Director);
        var cookie = $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";
        var (id, _) = await RetoEfirma(cookie);
        var (estado, _) = await EnviarEfirma(cookie, id, new byte[] { 1, 2, 3 }, new byte[256]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
        Assert.Equal(0L, await CertificadosDe(u));
    }

    /// <summary>RF-46: la e.firma puede ser ECDSA; se verifica con el hash de su curva.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_AceptaEcdsaP384()
    {
        var u = await Escenario.Usuario(Rol.Director);
        var cookie = $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var certDer = CertificadoEcdsa(ecdsa, HashAlgorithmName.SHA384);

        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmarEfirma(
            cookie, certDer, r => FirmaEcdsa(ecdsa, r, HashAlgorithmName.SHA384))).Estado);
        Assert.Equal(1L, await CertificadosDe(u));
    }

    /// <summary>RF-46: dos altas simultáneas solo dejan una e.firma.</summary>
    [Fact]
    public async Task Rf_Cta_Efirma_AltasSimultaneasDejanUnaSola()
    {
        var u = await Escenario.Usuario(Rol.Director);
        var cookie = $"catastro_sesion={await Escenario.Sesion(u, Rol.Director)}";
        using var rsa1 = RSA.Create(2048);
        using var rsa2 = RSA.Create(2048);
        var (id1, reto1) = await RetoEfirma(cookie);
        var (id2, reto2) = await RetoEfirma(cookie);

        var respuestas = await Task.WhenAll(
            EnviarEfirma(cookie, id1, CertificadoRsa(rsa1), FirmaRsa(rsa1, reto1)),
            EnviarEfirma(cookie, id2, CertificadoRsa(rsa2), FirmaRsa(rsa2, reto2)));

        Assert.Equal(
            new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
            respuestas.Select(r => r.Estado).OrderBy(e => (int)e).ToArray());
        Assert.Equal(1L, await CertificadosDe(u));
    }

    /// <summary>Un representante que no está en el padrón se da de alta con los datos del registro.</summary>
    [Fact]
    public async Task Rf_Cta_02_RegistroMoralDaDeAltaAlRepresentanteNuevo()
    {
        var curp = Escenario.CurpUnica().Valor;
        var (estado, _) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Nueva SA de CV",
            nombre = "luis",
            primer_apellido = "mora",
            curp,
            rfc = $"YY{(char)('A' + Random.Shared.Next(26))}990101{Random.Shared.Next(1000):D3}",
            correo = $"{Guid.CreateVersion7():N}@correo.mx",
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.Created, estado);

        await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        Assert.Equal("LUIS MORA", await c.ExecuteScalarAsync<string>(
            """
            SELECT r.nombres || ' ' || r.apellido_paterno
              FROM padron.persona m JOIN padron.persona r ON r.persona_id = m.representante_id
             WHERE r.curp_declarada = @curp AND r.provisional
            """,
            new { curp }));
    }

    /// <summary>RF-MOR-01/02: sin validar, la persona moral no tramita; con sus documentos y el Gestor, sí, y hereda a su persona del padrón.</summary>
    [Fact]
    public async Task Rf_Mor_01_LaPersonaMoralSeValida()
    {
        var (correo, rfc) = ($"{Guid.CreateVersion7():N}@empresa.mx", Escenario.RfcMoralUnico());
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Por Validar SA",
            nombre = "luis",
            primer_apellido = "mora",
            curp = Escenario.CurpUnica().Valor,
            rfc,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        })).Estado);
        await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
        var (_, cookie) = await Login(correo, Clave);
        await using var bd = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!));
        var colonia = await bd.ExecuteScalarAsync<long>(
            """
            INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
            VALUES (@nombre, 'colonia', '96400', ST_Multi(ST_Transform(ST_MakeEnvelope(330000, 2000000, 331000, 2001000, 32615), 4326)))
            RETURNING colonia_id
            """,
            new { nombre = $"Colonia prueba {Guid.CreateVersion7():N}" });
        var alta = new { tipo_predio = "urbano", superficie_m2 = "100", colonia_id = colonia, domicilio = "Calle 1 número 2" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/tramites/alta", cookie, alta)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/predios/vincular", cookie, new { rfc, folio_recibo = "X" })).Estado);

        async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Subir(string tipo)
        {
            using var http = Cliente(cookie);
            using var form = new MultipartFormDataContent { { new StringContent(tipo), "tipo" }, { new ByteArrayContent("%PDF-1.4 x"u8.ToArray()), "archivo", "a.pdf" } };
            var r = await http.PostAsync(U("/api/v1/cuentas/identidad/documentos"), form);
            return (r.StatusCode, JsonElement.Parse(await r.Content.ReadAsStringAsync()));
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Subir("ESCRITURA")).Estado);
        foreach (var t in new[] { "ACTA_CONSTITUTIVA", "PODER", "INE" })
        {
            Assert.Equal("sin_enviar", (await Subir(t)).Cuerpo.GetProperty("estado").GetString());
        }
        var (ges, gestor) = await Escenario.ClienteCon(api, Rol.Gestor);
        var id = await Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext", correo);
        var decision = U($"/api/v1/identidades/{id}/decision");
        async Task<HttpResponseMessage> Decidir(string d, string? motivo = null, long? vista = null) => await ges.PostAsJsonAsync(decision, new
        {
            decision = d,
            motivo,
            revision = vista ?? JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades/{id}"))).GetProperty("revision").GetInt64(),
        });
        Assert.Equal(HttpStatusCode.Conflict, (await Decidir("valida")).StatusCode);
        Assert.Equal("por_revisar", (await Subir("CONSTANCIA_RFC")).Cuerpo.GetProperty("estado").GetString());
        Assert.Contains(correo, await ges.GetStringAsync(U("/api/v1/identidades")), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await ges.GetAsync(U($"/api/v1/identidades/{id}/documentos/PODER"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", "/api/v1/identidades", cookie)).Estado);

        // Observada: corrige y vuelve a revisión. Observar sin motivo no se puede.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Decidir("observa")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decidir("observa", "El poder no se lee")).StatusCode);
        Assert.Equal("El poder no se lee", (await Pedir("GET", "/api/v1/cuentas/identidad", cookie)).Cuerpo.GetProperty("motivo").GetString());
        Assert.Equal("por_revisar", (await Subir("PODER")).Cuerpo.GetProperty("estado").GetString());

        // Esa empresa ya estaba en el padrón: la cuenta pasa a ser suya.
        await Escenario.Sql(
            """
            INSERT INTO padron.persona (tipo_persona, razon_social, rfc, representante_id)
            SELECT 'moral', 'POR VALIDAR SA', @rfc, persona_id FROM seguridad.usuario WHERE usuario_id = @u
            """,
            new { rfc, u = gestor.Valor });
        Assert.Equal(HttpStatusCode.Conflict, (await Decidir("valida", null, 1)).StatusCode); // vio otros documentos
        Assert.Equal(HttpStatusCode.OK, (await Decidir("valida")).StatusCode);
        Assert.Equal(rfc, await Escalar<string>("SELECT p.rfc FROM padron.persona p JOIN seguridad.usuario u USING (persona_id) WHERE u.correo = @correo::citext", correo));
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/tramites/alta", cookie, alta)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Subir("INE")).Estado);
    }

    /// <summary>RF-CTA-13: el Gestor valida en ventanilla a un ciudadano que aún no está en el padrón.</summary>
    [Fact]
    public async Task Rf_Cta_13_ElGestorValidaEnVentanilla()
    {
        var (correo, curp) = ($"{Guid.CreateVersion7():N}@correo.mx", Escenario.CurpUnica().Valor);
        await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
        await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var l = JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades?buscar={curp}")));
        var id = l[0].GetProperty("usuario_id").GetInt64();
        var decision = U($"/api/v1/identidades/{id}/decision");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ges.PostAsJsonAsync(decision, new { decision = "valida", revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ges.PostAsJsonAsync(decision, new { decision = "valida", motivo = "INE original en ventanilla", revision = 0 })).StatusCode);
        Assert.Equal(curp, await Escalar<string>("SELECT p.curp::text FROM padron.persona p JOIN seguridad.usuario u USING (persona_id) WHERE u.correo = @correo::citext", correo));
        Assert.Equal(HttpStatusCode.Conflict, (await ges.PostAsJsonAsync(decision, new { decision = "valida", motivo = "otra vez", revision = 0 })).StatusCode);
    }

    /// <summary>#678: dos Gestores abren la misma identidad; el segundo ya no valida encima de la corrección del primero.</summary>
    [Fact]
    public async Task Rf_Cta_13_DosGestoresNoDecidenEncimaUnoDelOtro()
    {
        var (correo, curp) = ($"{Guid.CreateVersion7():N}@correo.mx", Escenario.CurpUnica().Valor);
        await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
        await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
        var (g1, primero) = await Escenario.ClienteCon(api, Rol.Gestor);
        var (g2, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        async Task<JsonElement> Tarjeta() => JsonElement.Parse(await g2.GetStringAsync(U($"/api/v1/identidades?buscar={curp}")))[0];
        var id = (await Tarjeta()).GetProperty("usuario_id").GetInt64();
        // #721: sin decisión, la tarjeta no dice quién.
        Assert.Equal(JsonValueKind.Null, (await Tarjeta()).GetProperty("decidio").ValueKind);
        var detalle = U($"/api/v1/identidades/{id}");
        var decision = U($"/api/v1/identidades/{id}/decision");
        var vista = JsonElement.Parse(await g2.GetStringAsync(detalle)).GetProperty("revision").GetInt64();

        Assert.Equal(HttpStatusCode.OK, (await g1.PostAsJsonAsync(decision, new { decision = "observa", motivo = "La INE no se lee", revision = vista })).StatusCode);
        // #721: la lista dice qué Gestor decidió y cuándo.
        Assert.Equal(
            await Escenario.Escalar<string>("SELECT concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno) FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u", new { u = primero.Valor }),
            (await Tarjeta()).GetProperty("decidio").GetString());
        Assert.InRange((await Tarjeta()).GetProperty("decidida_en").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddMinutes(2));
        var segunda = await g2.PostAsJsonAsync(decision, new { decision = "valida", motivo = "INE original en ventanilla", revision = vista });

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Contains("Otro Gestor ya decidió", await segunda.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("observada", JsonElement.Parse(await g2.GetStringAsync(detalle)).GetProperty("resumen").GetProperty("estado").GetString());
        Assert.False(await Escalar<bool>("SELECT identidad_probada FROM seguridad.usuario WHERE correo = @correo::citext", correo));
        Assert.Equal(1, await Escalar<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND (payload->>'asunto' LIKE 'Corrige tus documentos%' OR payload->>'asunto' LIKE 'Validamos tu identidad%')", correo));
        // Con la revisión nueva ya se puede decidir.
        var nueva = JsonElement.Parse(await g2.GetStringAsync(detalle)).GetProperty("revision").GetInt64();
        Assert.NotEqual(vista, nueva);
        Assert.Equal(HttpStatusCode.OK, (await g2.PostAsJsonAsync(decision, new { decision = "valida", motivo = "INE original en ventanilla", revision = nueva })).StatusCode);
    }

    /// <summary>
    /// #763: un rechazo por error tiene salida. El Gestor lo reabre con motivo: pide corrección (la persona vuelve a subir
    /// sus documentos) o la valida en ventanilla. Rechazar otra vez sigue sin tener sentido.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_13_UnRechazoPorErrorSeReabreConMotivo()
    {
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        async Task<(string Correo, long Id, string Cookie)> Rechazada()
        {
            var (correo, curp) = ($"{Guid.CreateVersion7():N}@correo.mx", Escenario.CurpUnica().Valor);
            await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
            await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
            var (_, cookie) = await Login(correo, Clave);
            var id = await Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext", correo);
            var r = await Decidir(id, "rechaza", "La INE es de otra persona");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (correo, id, cookie!);
        }
        async Task<long> Revision(long id) => JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades/{id}"))).GetProperty("revision").GetInt64();
        async Task<HttpResponseMessage> Decidir(long id, string decision, string? motivo) =>
            await ges.PostAsJsonAsync(U($"/api/v1/identidades/{id}/decision"), new { decision, motivo, revision = await Revision(id) });
        async Task<HttpStatusCode> Subir(string cookie)
        {
            using var http = Cliente(cookie);
            using var form = new MultipartFormDataContent { { new StringContent("INE"), "tipo" }, { new ByteArrayContent("%PDF-1.4 ine"u8.ToArray()), "archivo", "ine.pdf" } };
            return (await http.PostAsync(U("/api/v1/cuentas/identidad/documentos"), form)).StatusCode;
        }

        // Rechazada: la persona no puede subir nada y rechazar otra vez es un conflicto.
        var (correo, id, cookie) = await Rechazada();
        Assert.Equal(HttpStatusCode.Conflict, await Subir(cookie));
        Assert.Equal(HttpStatusCode.Conflict, (await Decidir(id, "rechaza", "Otra vez")).StatusCode);

        // Reabrir pide motivo; con él, la cuenta vuelve a «observada», recibe el correo y puede subir de nuevo.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Decidir(id, "observa", null)).StatusCode);
        var reabre = await Decidir(id, "observa", "Se rechazó por error; sube tu INE otra vez");
        Assert.Equal(HttpStatusCode.OK, reabre.StatusCode);
        Assert.Equal("observada", JsonElement.Parse(await reabre.Content.ReadAsStringAsync()).GetProperty("resumen").GetProperty("estado").GetString());
        Assert.Equal(1, await Escalar<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE payload->>'para' = @correo AND payload->>'asunto' LIKE 'Corrige tus documentos%'", correo));
        Assert.Equal(HttpStatusCode.OK, await Subir(cookie));
        // Queda en la bitácora: de «rechazada» a «observada», con el motivo nuevo.
        Assert.Equal(1, await Escenario.Escalar<int>(
            """
            SELECT count(*)::int FROM auditoria.bitacora
             WHERE entidad = 'seguridad.validacion_identidad' AND entidad_id = @id
               AND valor_anterior ->> 'estado' = 'rechazada' AND valor_nuevo ->> 'estado' = 'observada'
               AND valor_nuevo ->> 'motivo' = 'Se rechazó por error; sube tu INE otra vez'
            """, new { id = id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        // En ventanilla, otra rechazada se valida directo, también con motivo.
        var (_, otra, _) = await Rechazada();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Decidir(otra, "valida", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decidir(otra, "valida", "INE original revisada en ventanilla")).StatusCode);
        Assert.True(await Escenario.Escalar<bool>("SELECT identidad_probada FROM seguridad.usuario WHERE usuario_id = @otra", new { otra }));
    }

    /// <summary>
    /// #1089: el Gestor filtra la lista por estado y tipo de persona. Sin filtro ve lo que espera revisión; al buscar una
    /// cuenta, en cualquier estado sin validar. Un filtro que no existe es 422.
    /// </summary>
    [Fact]
    public async Task Rf_Cta_16_ElGestorFiltraIdentidadesPorEstadoYTipo()
    {
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        async Task<string> Cuenta()
        {
            var correo = $"{Guid.CreateVersion7():N}@correo.mx";
            await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp = Escenario.CurpUnica().Valor, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
            await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
            return correo;
        }
        async Task Decidir(string correo, string decision)
        {
            var id = await Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext", correo);
            var revision = JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades/{id}"))).GetProperty("revision").GetInt64();
            Assert.Equal(HttpStatusCode.OK, (await ges.PostAsJsonAsync(U($"/api/v1/identidades/{id}/decision"), new { decision, motivo = "La INE no se lee", revision })).StatusCode);
        }
        async Task<string[]> Estados(string consulta) =>
            [.. JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades?{consulta}"))).EnumerateArray().Select(f => f.GetProperty("estado").GetString()!)];

        var (observada, rechazada, sinEnviar) = (await Cuenta(), await Cuenta(), await Cuenta());
        await Decidir(observada, "observa");
        await Decidir(rechazada, "rechaza");

        // Al buscar, sin estado, sale en cualquiera; con estado, solo si coincide.
        Assert.Equal(["rechazada"], await Estados($"buscar={rechazada}"));
        Assert.Equal(["rechazada"], await Estados($"buscar={rechazada}&estado=rechazada"));
        Assert.Empty(await Estados($"buscar={rechazada}&estado=observada"));
        Assert.Equal(["observada"], await Estados($"buscar={observada}&estado=observada"));
        Assert.Equal(["sin_enviar"], await Estados($"buscar={sinEnviar}&estado=todas"));
        Assert.Empty(await Estados($"buscar={sinEnviar}&estado=por_revisar"));
        // Por tipo de persona: las tres son personas físicas.
        Assert.Equal(["observada"], await Estados($"buscar={observada}&tipo=fisica"));
        Assert.Empty(await Estados($"buscar={observada}&tipo=moral"));
        // Sin nada, solo lo que espera revisión; con estado, solo ese.
        Assert.All(await Estados(""), e => Assert.Equal("por_revisar", e));
        Assert.All(await Estados("estado=rechazada"), e => Assert.Equal("rechazada", e));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ges.GetAsync(U("/api/v1/identidades?estado=validada"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ges.GetAsync(U("/api/v1/identidades?tipo=empresa"))).StatusCode);
    }

    /// <summary>
    /// #1091: en revisión ya no se sube nada; el Gestor pide corrección una sola vez y, cuando la persona sube la INE
    /// corregida, la reemplaza (#679): queda una sola fila y el archivo viejo se manda a borrar. Un Gestor que veía la
    /// versión anterior recibe 409 (#678).
    /// </summary>
    [Fact]
    public async Task Rf_Cta_13_SoloSeSubeDeNuevoCuandoElGestorPideCorreccion()
    {
        var (correo, curp) = ($"{Guid.CreateVersion7():N}@correo.mx", Escenario.CurpUnica().Valor);
        await Pedir("POST", "/api/v1/cuentas", null, new { nombre = "ana", primer_apellido = "ruiz", curp, correo, celular = Escenario.CelularUnico(), contrasena = Clave });
        await Pedir("POST", "/api/v1/cuentas/verificar-correo", null, new { token = Token(await UltimoHtmlPara(correo)) });
        var (_, cookie) = await Login(correo, Clave);
        async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Subir(byte[] archivo)
        {
            using var http = Cliente(cookie);
            using var form = new MultipartFormDataContent { { new StringContent("INE"), "tipo" }, { new ByteArrayContent(archivo), "archivo", "ine.pdf" } };
            var r = await http.PostAsync(U("/api/v1/cuentas/identidad/documentos"), form);
            return (r.StatusCode, JsonElement.Parse(await r.Content.ReadAsStringAsync()));
        }
        Task<string[]> Llaves() => Escenario.Escalar<string[]>(
            "SELECT coalesce(array_agg(d.storage_key), '{}') FROM seguridad.documento_identidad d JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext",
            new { correo });
        Task<DateTime> EnviadaEn() => Escalar<DateTime>(
            "SELECT v.enviada_en FROM seguridad.validacion_identidad v JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext", correo);

        Assert.Equal("por_revisar", (await Subir("%PDF-1.4 primera"u8.ToArray())).Cuerpo.GetProperty("estado").GetString());
        var primera = Assert.Single(await Llaves());
        var enviada = await EnviadaEn();
        var (ges, _) = await Escenario.ClienteCon(api, Rol.Gestor);
        var id = await Escalar<long>("SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext", correo);
        async Task<long> Revision() => JsonElement.Parse(await ges.GetStringAsync(U($"/api/v1/identidades/{id}"))).GetProperty("revision").GetInt64();
        async Task<HttpResponseMessage> PedirCorreccion() =>
            await ges.PostAsJsonAsync(U($"/api/v1/identidades/{id}/decision"), new { decision = "observa", motivo = "La INE no se lee", revision = await Revision() });

        // En revisión no se cambia nada: 409 y queda lo que ya estaba, sin perder el lugar en la fila.
        var (enRevision, problemaRevision) = await Subir("%PDF-1.4 segunda"u8.ToArray());
        Assert.Equal(HttpStatusCode.Conflict, enRevision);
        Assert.Contains("ya están en revisión", problemaRevision.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(primera, Assert.Single(await Llaves()));
        Assert.Equal(enviada, await EnviadaEn());

        // El Gestor pide corrección una vez; otra vez, antes de que la persona suba algo, es 409.
        Assert.Equal(HttpStatusCode.OK, (await PedirCorreccion()).StatusCode);
        var otraVez = await PedirCorreccion();
        Assert.Equal(HttpStatusCode.Conflict, otraVez.StatusCode);
        Assert.Contains("Ya pediste corrección", await otraVez.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var vista = await Revision();

        // Con la corrección pedida, la INE nueva reemplaza a la anterior y vuelve a revisión.
        var (estado, cuerpo) = await Subir("%PDF-1.4 segunda"u8.ToArray());
        Assert.Equal(HttpStatusCode.OK, estado);
        Assert.Equal("por_revisar", cuerpo.GetProperty("estado").GetString());
        var segunda = Assert.Single(await Llaves());
        Assert.NotEqual(primera, segunda);
        Assert.Equal(HttpStatusCode.Conflict, (await Subir("%PDF-1.4 tercera"u8.ToArray())).Estado);
        // Ya con la corrección subida, se puede pedir otra.
        Assert.Equal(HttpStatusCode.OK, (await PedirCorreccion()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Subir("%PDF-1.4 cuarta"u8.ToArray())).Estado);
        var cuarta = Assert.Single(await Llaves());
        Assert.Equal(1, await Escenario.Escalar<int>(
            "SELECT count(*)::int FROM auditoria.cola_trabajo WHERE tipo = 'limpiar_archivo' AND payload->>'llave' = @llave AND ejecutar_en <= now()",
            new { llave = primera }));
        var decision = await ges.PostAsJsonAsync(U($"/api/v1/identidades/{id}/decision"), new { decision = "valida", motivo = "INE original", revision = vista });
        Assert.Equal(HttpStatusCode.Conflict, decision.StatusCode);
        Assert.Contains("Los documentos cambiaron", await decision.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Un archivo que no es PDF, JPG ni PNG dice por qué y no toca lo que ya estaba.
        var (rechazo, problema) = await Subir("MZ ejecutable"u8.ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazo);
        Assert.Equal("Solo se aceptan PDF, JPG o PNG", problema.GetProperty("campos").GetProperty("archivo").GetString());
        Assert.Equal(cuarta, Assert.Single(await Llaves()));
    }

    /// <summary>#812: la base también decide quién ve y quién cambia los datos de una persona.</summary>
    [Fact]
    public async Task Rls_Personas()
    {
        var (_, ciudadano) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, moral) = await Escenario.ClienteCon(api, Rol.Moral);
        var (yo, empresa) = (await Escenario.PersonaDe(ciudadano), await Escenario.PersonaDe(moral));
        async Task<PersonaId> Otra() => await Escenario.PersonaDe(await Escenario.Usuario(Rol.Ciudadano));
        var (dueno, representante, titular, ajeno) = (await Otra(), await Otra(), await Otra(), await Otra());
        var gestor = await Escenario.Usuario(Rol.Gestor);
        var (predio, _) = await Escenario.Predio(dueno);
        await Escenario.Sql(
            """
            INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio) VALUES (@yo, @predio, @dueno, 'curp');
            UPDATE padron.persona SET representante_id = @representante WHERE persona_id = @empresa;
            INSERT INTO tramites.tramite (tipo, solicitante_id, titular_id, fecha_limite, asignado_a)
            VALUES ('alta', @ciudadano, @titular, catalogo.hoy() + 30, @gestor);
            """,
            new { yo = yo.Valor, predio, dueno = dueno.Valor, representante = representante.Valor, empresa = empresa.Valor, ciudadano = ciudadano.Valor, titular = titular.Valor, gestor = gestor.Valor });
        var elGestor = await Escenario.PersonaDe(gestor);
        var todas = new[] { yo, empresa, dueno, representante, titular, ajeno, elGestor }.Select(p => p.Valor).Order().ToList();

        async Task<T> Como<T>(string rol, long? usuario, bool sistema, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> que)
        {
            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL")!));
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync(
                "SELECT set_config('app.usuario_id', @u, true), set_config('app.rol', @rol, true), set_config('app.sistema', @s, true)",
                new { u = usuario?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", rol, s = sistema ? "si" : "" }, tx);
            return await que(c, tx);
        }

        Task<List<long>> Ve(string rol, long? usuario = null, bool sistema = false) => Como(rol, usuario, sistema, async (c, tx) =>
            (await c.QueryAsync<long>("SELECT persona_id FROM padron.persona WHERE persona_id = ANY (@todas) ORDER BY 1", new { todas }, tx)).ToList());

        // Él, el dueño del predio que vinculó, a nombre de quién va su trámite y el Gestor que lo lleva.
        Assert.Equal(new[] { yo, dueno, titular, elGestor }.Select(p => p.Valor).Order(), await Ve("CIU", ciudadano.Valor));
        Assert.Equal(new[] { empresa, representante }.Select(p => p.Valor).Order(), await Ve("MOR", moral.Valor));
        foreach (var personal in new[] { "GES", "DIR", "ADM" })
        {
            Assert.Equal(todas, await Ve(personal));
        }
        Assert.Equal(todas, await Ve("", sistema: true)); // el worker
        Assert.Empty(await Ve("")); // sin sesión
        Assert.Empty(await Ve("CIU", sistema: true)); // un rol sin usuario no se cuela con app.sistema

        // Escribir: el Administrador y el sistema; los demás, solo por las funciones.
        const string alta = "INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, provisional, curp_declarada) VALUES ('fisica', 'X', 'Y', true, @curp)";
        const string cambio = "UPDATE padron.persona SET nombres = 'Otro' WHERE persona_id = @yo";
        var args = new { yo = yo.Valor, curp = Escenario.CurpUnica().Valor };
        foreach (var (rol, usuario) in new (string, long?)[] { ("CIU", ciudadano.Valor), ("MOR", moral.Valor), ("GES", gestor.Valor), ("DIR", null), ("", null) })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => Como(rol, usuario, false, (c, tx) => c.ExecuteAsync(alta, args, tx)));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
            Assert.Equal(0, await Como(rol, usuario, false, (c, tx) => c.ExecuteAsync(cambio, args, tx)));
        }
        foreach (var (rol, sistema) in new[] { ("ADM", false), ("", true) })
        {
            Assert.Equal(1, await Como(rol, null, sistema, (c, tx) => c.ExecuteAsync(alta, args, tx)));
            Assert.Equal(1, await Como(rol, null, sistema, (c, tx) => c.ExecuteAsync(cambio, args, tx)));
        }
    }

    /// <summary>Con un rol que no está en la base (falta migrar), el alta falla en vez de decir que la creó.</summary>
    [Fact]
    public async Task CrearCuentaConRolInexistenteFalla()
    {
        var cuenta = new NuevaCuenta(
            NuevaPersonaFisica.Nueva("ana", "pérez", null, Escenario.CurpUnica(), null),
            Correo.Nuevo($"{Guid.CreateVersion7():N}@prueba.mx"), Celular.Nuevo("229 123 4567"), "$argon2id$falso", "ZZZ");
        await using var tx = await api.Services.GetRequiredService<PgSistema>().Iniciar(Contexto.Sistema());
        await Assert.ThrowsAsync<InvalidOperationException>(() => tx.CrearCuenta(cuenta));
    }

    /// <summary>Portada de cuentas.rs: el repositorio contra PostgreSQL (sin confirmar: rollback).</summary>
    [Fact]
    public async Task RepoAltaBusquedaBloqueoYTokens()
    {
        var curp = Escenario.CurpUnica();
        var correo = Correo.Nuevo($"{Guid.CreateVersion7():N}@Prueba.MX");
        var cuenta = new NuevaCuenta(
            NuevaPersonaFisica.Nueva("ana", "pérez", null, curp, null), correo, Celular.Nuevo("229 123 4567"), "$argon2id$falso", "CIU");

        await using var tx = await api.Services.GetRequiredService<PgSistema>().Iniciar(Contexto.Sistema());
        Assert.False(await tx.ExisteCurp(curp));
        var id = await tx.CrearCuenta(cuenta);
        Assert.True(await tx.ExisteCurp(curp));
        Assert.True(await tx.ExisteCorreo(correo));

        var u = (await tx.UsuarioPorCorreo(correo))!;
        Assert.Equal((id, Rol.Ciudadano, EstadoUsuario.Pendiente), (u.Id, u.Rol, u.Estado));
        var ahora = DateTimeOffset.UtcNow;
        for (var i = 0; i < 4; i++)
        {
            await tx.RegistrarFalloAcceso(id, ahora);
        }
        (await tx.UsuarioPorCorreo(correo))!.PuedeIntentar(ahora);
        await tx.RegistrarFalloAcceso(id, ahora);
        Assert.Throws<Prohibido>(() => tx.UsuarioPorCorreo(correo).Result!.PuedeIntentar(ahora));

        // Token: se consume una sola vez y no después de expirar. #772: el más nuevo anula al anterior.
        var (bueno, viejo) = (Hash.Sha256($"bueno-{id}"), Hash.Sha256($"viejo-{id}"));
        var p = PropositoToken.VerificarCorreo;
        await tx.CrearToken(id, p, viejo, ahora.AddMinutes(-1));
        await tx.CrearToken(id, p, bueno, ahora + p.Vigencia());
        Assert.Equal(id, await tx.ConsumirToken(p, bueno, ahora));
        Assert.Null(await tx.ConsumirToken(p, bueno, ahora));
        Assert.Null(await tx.ConsumirToken(p, viejo, ahora));
        Assert.Null(await tx.ConsumirToken(PropositoToken.RecuperarPassword, bueno, ahora));

        Assert.Equal(Rol.Director, (await tx.RolPorClave("DIR"))!.Base);
        Assert.Null(await tx.RolPorClave("XYZ"));
    }

    private async Task<(HttpStatusCode Estado, JsonElement Cuerpo)> SubirIneRegistro(string token, byte[] archivo)
    {
        using var http = Cliente(null);
        using var form = new MultipartFormDataContent { { new StringContent(token), "token" }, { new ByteArrayContent(archivo), "archivo", "ine.pdf" } };
        var r = await http.PostAsync(U("/api/v1/cuentas/registro/ine"), form);
        var texto = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, texto.Length > 0 ? JsonElement.Parse(texto) : default);
    }

    /// <summary>#966: el registro devuelve un token para subir la INE; la persona física queda en revisión con el Gestor.</summary>
    [Fact]
    public async Task Rf_Cta_01_ElRegistroSubeLaIneYQuedaEnRevision()
    {
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = Escenario.CurpUnica().Valor,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.Created, estado);
        var token = r.GetProperty("token_identidad").GetString()!;

        // Un archivo que no es PDF, JPG ni PNG no gasta el token.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubirIneRegistro(token, "hola"u8.ToArray())).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await SubirIneRegistro(token, "%PDF-1.4 ine"u8.ToArray())).Estado);
        Assert.Equal("por_revisar", await Escalar<string>(
            "SELECT v.estado FROM seguridad.validacion_identidad v JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext", correo));
        Assert.Equal("INE", await Escalar<string>(
            "SELECT d.clave FROM seguridad.documento_identidad d JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext", correo));

        // Un solo uso, y un token inventado no sirve.
        var (otraVez, problema) = await SubirIneRegistro(token, "%PDF-1.4 otra"u8.ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otraVez);
        Assert.True(problema.GetProperty("campos").TryGetProperty("token", out _));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubirIneRegistro("inventado", "%PDF-1.4 x"u8.ToArray())).Estado);
    }

    /// <summary>#966: la persona moral sube en el registro la INE del representante; los otros 3 documentos siguen pendientes.</summary>
    [Fact]
    public async Task Rf_Cta_01_LaPersonaMoralSubeLaIneYSigueSinEnviar()
    {
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var (estado, r) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            tipo_persona = "moral",
            razon_social = "Registro Con INE SA de CV",
            nombre = "luis",
            primer_apellido = "mora",
            curp = Escenario.CurpUnica().Valor,
            rfc = $"YY{(char)('A' + Random.Shared.Next(26))}990101{Random.Shared.Next(1000):D3}",
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        Assert.Equal(HttpStatusCode.Created, estado);

        Assert.Equal(HttpStatusCode.NoContent, (await SubirIneRegistro(r.GetProperty("token_identidad").GetString()!, "%PDF-1.4 ine"u8.ToArray())).Estado);
        Assert.Equal(0L, await Escalar<long>(
            "SELECT count(*) FROM seguridad.validacion_identidad v JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext", correo));
        Assert.Equal("INE", await Escalar<string>(
            "SELECT d.clave FROM seguridad.documento_identidad d JOIN seguridad.usuario u USING (usuario_id) WHERE u.correo = @correo::citext", correo));
    }

    /// <summary>#966: el token vence a los 60 minutos.</summary>
    [Fact]
    public async Task Rf_Cta_01_ElTokenDeLaIneVence()
    {
        var correo = $"{Guid.CreateVersion7():N}@correo.mx";
        var (_, r) = await Pedir("POST", "/api/v1/cuentas", null, new
        {
            nombre = "ana",
            primer_apellido = "pérez",
            curp = Escenario.CurpUnica().Valor,
            correo,
            celular = Escenario.CelularUnico(),
            contrasena = Clave,
        });
        await using (var c = await Dueno())
        {
            await c.ExecuteAsync(
                """
                UPDATE seguridad.token_un_uso SET expira = now() - interval '1 minute'
                 WHERE proposito = 'subir_identidad' AND usuario_id = (SELECT usuario_id FROM seguridad.usuario WHERE correo = @correo::citext)
                """,
                new { correo });
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubirIneRegistro(r.GetProperty("token_identidad").GetString()!, "%PDF-1.4 x"u8.ToArray())).Estado);
    }
}
