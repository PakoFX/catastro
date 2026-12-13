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
/// RF-ADM-01/02: backoffice de usuarios, roles, tarifas, catálogos, bitácora y panel. Portadas de
/// crates/api/tests/{administracion,roles}.rs, más las pruebas de autorización por rol.
/// </summary>
[Trait("Category", "Integracion")]
public sealed class AdministracionPruebas(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    private const string Clave = "una-contrasena-larga";

    private static string UrlDueno => Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")!);

    private static NpgsqlConnection Dueno() => new(UrlDueno);

    private sealed record UsuarioPrueba(long Id, long PersonaId, string Correo);

    /// <summary>Usuario verificado del rol con el hash dado (como comun::crear_usuario).</summary>
    private static async Task<UsuarioPrueba> CrearUsuario(Rol rol, string hash = "x")
    {
        var id = await Escenario.Usuario(rol);
        await using var c = Dueno();
        var (persona, correo) = await c.QuerySingleAsync<(long, string)>(
            "UPDATE seguridad.usuario SET password_hash = @hash, estado = 'verificada' WHERE usuario_id = @id RETURNING persona_id, correo::text",
            new { hash, id = id.Valor });
        return new UsuarioPrueba(id.Valor, persona, correo);
    }

    /// <summary>Sesión directa en la base; <paramref name="mfa"/> = segundo factor ya confirmado.</summary>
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

    private Task<(HttpStatusCode Estado, JsonElement Cuerpo)> Get(string ruta, string cookie) => Pedir("GET", ruta, cookie);

    private async Task<HttpStatusCode> Login(string correo) =>
        (await Pedir("POST", "/api/v1/sesiones", null, new { correo, contrasena = Clave })).Estado;

    /// <summary>Lo que el trigger de la bitácora guarda tal cual (hashes, secretos) jamás sale por la API.</summary>
    private static void SinSecretos(JsonElement cuerpo, params string[] secretos)
    {
        var texto = cuerpo.GetRawText();
        foreach (var s in secretos)
        {
            Assert.DoesNotContain(s, texto, StringComparison.Ordinal);
        }
    }

    private static JsonElement.ArrayEnumerator Elementos(JsonElement j) => j.GetProperty("elementos").EnumerateArray();

    /// <summary>RF-ADM-01: el ciudadano no entra a nada del backoffice; el personal sin TOTP tampoco.</summary>
    [Fact]
    public async Task Rf_Adm_01_CiudadanoRecibe403EnCadaEndpoint()
    {
        var ciu = await CrearUsuario(Rol.Ciudadano);
        var cookie = await Sesion(ciu.Id, true);
        var id = ciu.Id;
        var casos = new (string Metodo, string Ruta, object? Cuerpo)[]
        {
            ("GET", "/api/v1/usuarios", null),
            ("GET", $"/api/v1/usuarios/{id}", null),
            ("PUT", $"/api/v1/usuarios/{id}/rol", new { rol = "DIR" }),
            ("POST", $"/api/v1/usuarios/{id}/bloquear", new { motivo = "prueba de permisos" }),
            ("POST", $"/api/v1/usuarios/{id}/desbloquear", null),
            ("DELETE", $"/api/v1/usuarios/{id}/totp", null),
            ("DELETE", $"/api/v1/usuarios/{id}/sesiones", null),
            ("GET", "/api/v1/roles", null),
            ("GET", "/api/v1/bitacora", null),
            ("GET", "/api/v1/bitacora/entidades", null),
            ("GET", "/api/v1/solicitudes", null),
            ("GET", "/api/v1/tarifas", null),
            ("POST", "/api/v1/tarifas", new { tipo_tramite = "cedula", concepto = "x", monto = "1.00", vigente_desde = "2099-01-01" }),
            ("GET", "/api/v1/catalogos", null),
            ("GET", "/api/v1/catalogos/tarifa", null),
            ("GET", "/api/v1/panel/resumen", null),
        };
        foreach (var (metodo, ruta, cuerpo) in casos)
        {
            var (e, p) = await Pedir(metodo, ruta, cookie, cuerpo);
            Assert.True(e == HttpStatusCode.Forbidden, $"{metodo} {ruta}: {e}");
            Assert.Equal("prohibido", p.GetProperty("type").GetString());
            Assert.True((await Pedir(metodo, ruta, null, cuerpo)).Estado == HttpStatusCode.Unauthorized, $"{metodo} {ruta} sin sesión");
        }
        // Un administrador sin segundo factor en la sesión tampoco opera.
        var a = await CrearUsuario(Rol.Administrador);
        var sinMfa = await Sesion(a.Id, false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/api/v1/usuarios", sinMfa)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/api/v1/panel/resumen", sinMfa)).Estado);
        // Ventanilla: personal sin permisos de administración; ve el panel sin los bloques de ADM.
        var ven = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/api/v1/bitacora", ven)).Estado);
        var (e2, panel) = await Get("/api/v1/panel/resumen", ven);
        Assert.Equal(HttpStatusCode.OK, e2);
        foreach (var bloque in new[] { "usuarios", "solicitudes_24h", "bitacora_7_dias" })
        {
            Assert.True(!panel.TryGetProperty(bloque, out var v) || v.ValueKind == JsonValueKind.Null, bloque);
        }
    }

    /// <summary>Autorización por rol: quién entra a usuarios, roles, bitácora, catálogos y panel.</summary>
    [Theory]
    [InlineData(Rol.Ciudadano, 403, 403, 403, 403)]
    [InlineData(Rol.Moral, 403, 403, 403, 403)]
    [InlineData(Rol.Gestor, 403, 403, 403, 200)]
    [InlineData(Rol.Director, 403, 200, 403, 200)]
    [InlineData(Rol.Administrador, 200, 200, 200, 200)]
    public async Task PermisosDeAdministracionPorRol(Rol rol, int usuarios, int bitacora, int catalogos, int panel)
    {
        var cookie = await Sesion((await CrearUsuario(rol)).Id, true);
        Assert.Equal((usuarios, usuarios), ((int)(await Get("/api/v1/usuarios", cookie)).Estado, (int)(await Get("/api/v1/roles", cookie)).Estado));
        Assert.Equal(bitacora, (int)(await Get("/api/v1/bitacora", cookie)).Estado);
        Assert.Equal(catalogos, (int)(await Get("/api/v1/catalogos", cookie)).Estado);
        Assert.Equal(panel, (int)(await Get("/api/v1/panel/resumen", cookie)).Estado);
    }

    /// <summary>RF-ADM-01: lista de usuarios con búsqueda, filtros y paginación estable, sin secretos.</summary>
    [Fact]
    public async Task Rf_Adm_01_ListaFiltraYPaginaUsuarios()
    {
        var (_, cookie) = await Adm();
        var marca = $"MARCA{Guid.CreateVersion7():N}".ToUpperInvariant();
        var ids = new List<long>();
        foreach (var rol in new[] { Rol.Gestor, Rol.Gestor, Rol.Director })
        {
            var u = await CrearUsuario(rol, "hash-que-no-debe-salir");
            await Escenario.Sql("UPDATE padron.persona SET nombres = @marca WHERE persona_id = @p", new { marca, p = u.PersonaId });
            ids.Add(u.Id);
        }
        var (e, todos) = await Get($"/api/v1/usuarios?q={marca.ToLowerInvariant()}", cookie);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(3, todos.GetProperty("total").GetInt64());
        Assert.Equal(Enumerable.Reverse(ids), Elementos(todos).Select(u => u.GetProperty("id").GetInt64())); // del más reciente al más antiguo
        var primero = Elementos(todos).First();
        Assert.Equal("DIR", primero.GetProperty("rol").GetProperty("clave").GetString());
        Assert.Equal("activo", primero.GetProperty("estado").GetString());
        Assert.False(primero.GetProperty("tiene_totp").GetBoolean());
        Assert.StartsWith(marca, primero.GetProperty("nombre").GetString(), StringComparison.Ordinal);
        SinSecretos(todos, "hash-que-no-debe-salir", "password", "totp_secreto");

        var (_, p1) = await Get($"/api/v1/usuarios?q={marca}&por_pagina=2", cookie);
        var (_, p2) = await Get($"/api/v1/usuarios?q={marca}&por_pagina=2&pagina=2", cookie);
        Assert.Equal((2, 3L), (Elementos(p1).Count(), p1.GetProperty("total").GetInt64()));
        Assert.Equal(ids[0], Elementos(p2).Single().GetProperty("id").GetInt64());
        Assert.Equal(2, (await Get($"/api/v1/usuarios?q={marca}&rol=GES", cookie)).Cuerpo.GetProperty("total").GetInt64());
        Assert.Equal(0, (await Get($"/api/v1/usuarios?q={marca}&estado=bloqueado", cookie)).Cuerpo.GetProperty("total").GetInt64());
        var (e2, err) = await Get("/api/v1/usuarios?rol=X1&estado=raro&por_pagina=500", cookie);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        foreach (var campo in new[] { "rol", "estado", "por_pagina" })
        {
            Assert.Equal(JsonValueKind.String, err.GetProperty("campos").GetProperty(campo).ValueKind);
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get("/api/v1/usuarios?pagina=abc", cookie)).Estado);

        var (e3, detalle) = await Get($"/api/v1/usuarios/{ids[0]}", cookie);
        Assert.Equal(HttpStatusCode.OK, e3);
        Assert.Equal("GES", detalle.GetProperty("usuario").GetProperty("rol").GetProperty("clave").GetString());
        Assert.Contains(detalle.GetProperty("permisos").EnumerateArray(), p => p.GetString() == "documento:revisar:todos");
        SinSecretos(detalle, "hash-que-no-debe-salir");
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/api/v1/usuarios/999999999", cookie)).Estado);

        var (e4, roles) = await Get("/api/v1/roles", cookie);
        Assert.Equal(HttpStatusCode.OK, e4);
        Assert.Equal(5, Elementos(roles).Count(r => r.GetProperty("sistema").GetBoolean())); // otra prueba puede tener uno creado
        var admRol = Elementos(roles).First(r => r.GetProperty("clave").GetString() == "ADM");
        Assert.True(admRol.GetProperty("usuarios").GetInt64() >= 1);
        // MIG-13 (#451, ADR-0011): ve trámites y reasigna casos, pero no firma, autoriza, cobra ni pide trámites.
        var deAdm = admRol.GetProperty("permisos").EnumerateArray().Select(p => p.GetProperty("permiso").GetString()!).ToList();
        Assert.Contains("tramite:ver:todos", deAdm);
        Assert.Contains("caso:reasignar:todos", deAdm);
        Assert.DoesNotContain(deAdm, p => p.StartsWith("cedula:", StringComparison.Ordinal) || p.StartsWith("movimiento:", StringComparison.Ordinal)
            || p.StartsWith("pago:", StringComparison.Ordinal) || p.StartsWith("tramite:solicitar:", StringComparison.Ordinal));
    }

    /// <summary>RF-ADM-01: cambiar el rol cierra las sesiones de la cuenta; nadie se cambia el suyo.</summary>
    [Fact]
    public async Task Rf_Adm_01_CambioDeRolRevocaSesiones()
    {
        var (yo, cookie) = await Adm();
        var otro = await CrearUsuario(Rol.Gestor);
        var suSesion = await Sesion(otro.Id, true);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/v1/sesiones/actual", suSesion)).Estado);
        var ruta = $"/api/v1/usuarios/{otro.Id}/rol";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", ruta, cookie, new { rol = "DIR" })).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", suSesion)).Estado); // la sesión vieja se cerró
        var (_, d) = await Get($"/api/v1/usuarios/{otro.Id}", cookie);
        Assert.Equal("DIR", d.GetProperty("usuario").GetProperty("rol").GetProperty("clave").GetString());
        Assert.Equal(0, d.GetProperty("sesiones_activas").GetInt64());
        var (e, p) = await Pedir("PUT", ruta, cookie, new { rol = "DIR" });
        Assert.Equal((HttpStatusCode.Conflict, "conflicto-estado"), (e, p.GetProperty("type").GetString()));
        (e, p) = await Pedir("PUT", ruta, cookie, new { rol = "JEFE" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("rol").ValueKind);
        (e, p) = await Pedir("PUT", ruta, cookie, new { rol = "MOR" }); // notaría sin notaría asignada
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("rol").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("PUT", $"/api/v1/usuarios/{yo.Id}/rol", cookie, new { rol = "DIR" })).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("PUT", "/api/v1/usuarios/999999999/rol", cookie, new { rol = "DIR" })).Estado);
        // Desde #52: un campo obligatorio que falta sale con su nombre.
        (e, p) = await Pedir("PUT", ruta, cookie, new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal("Este dato es obligatorio", p.GetProperty("campos").GetProperty("rol").GetString());
    }

    /// <summary>RF-ADM-01: el bloqueo impide entrar y cierra sesiones; nadie se bloquea a sí mismo.</summary>
    [Fact]
    public async Task Rf_Adm_01_BloqueoImpideLoginYNoAplicaASiMismo()
    {
        var (yo, cookie) = await Adm();
        var otro = await CrearUsuario(Rol.Ciudadano, await new Argon().Hashear(Contrasena.Nueva(Clave)));
        Assert.Equal(HttpStatusCode.NoContent, await Login(otro.Correo));
        var suSesion = await Sesion(otro.Id, false);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id}/bloquear", cookie, new { motivo = "probar el autobloqueo" })).Estado);
        var bloquear = $"/api/v1/usuarios/{otro.Id}/bloquear";
        var (e, p) = await Pedir("POST", bloquear, cookie, new { motivo = " x " });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("motivo").ValueKind);
        var motivo = $"Suplantación reportada {Guid.CreateVersion7():N}";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", bloquear, cookie, new { motivo })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", bloquear, cookie, new { motivo })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, await Login(otro.Correo));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", suSesion)).Estado);
        Assert.Equal("bloqueado", (await Get($"/api/v1/usuarios/{otro.Id}", cookie)).Cuerpo.GetProperty("usuario").GetProperty("estado").GetString());
        // El motivo queda en la bitácora como evento de dominio.
        var (_, b) = await Get($"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={otro.Id}&accion=bloquear", cookie);
        Assert.Equal(1, b.GetProperty("total").GetInt64());
        var ev = Elementos(b).Single();
        Assert.Equal(yo.Id, ev.GetProperty("usuario").GetProperty("id").GetInt64());
        Assert.Equal(motivo, ev.GetProperty("cambios")[0].GetProperty("nuevo").GetString());
        var desbloquear = $"/api/v1/usuarios/{otro.Id}/desbloquear";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", desbloquear, cookie)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", desbloquear, cookie)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, await Login(otro.Correo));
    }

    /// <summary>#769: la bitácora tiene RLS. Solo la lee quien tiene `bitacora:leer:todos`, y nadie registra eventos a nombre de otro.</summary>
    [Fact]
    public async Task Rf_Adm_02_BitacoraConRls()
    {
        var (yo, cookie) = await Adm();
        var ges = await CrearUsuario(Rol.Gestor);
        // Algo que leer: un evento de dominio del ADM.
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", $"/api/v1/usuarios/{ges.Id}/sesiones", cookie)).Estado);

        async Task<long> Cuenta(long usuario, Rol rol)
        {
            await using var c = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL")!));
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            await c.ExecuteAsync("SELECT set_config('app.usuario_id', @u, true), set_config('app.rol', @r, true)",
                new { u = usuario.ToString(CultureInfo.InvariantCulture), r = EnumBd.Texto(rol) }, tx);
            return await c.ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.bitacora", transaction: tx);
        }
        Assert.True(await Cuenta(yo.Id, Rol.Administrador) > 0);
        Assert.Equal(0, await Cuenta(ges.Id, Rol.Gestor));

        await using var app = new NpgsqlConnection(Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL")!));
        await app.OpenAsync();
        await using var t = await app.BeginTransactionAsync();
        await app.ExecuteAsync("SELECT set_config('app.usuario_id', @u, true)", new { u = ges.Id.ToString(CultureInfo.InvariantCulture) }, t);
        var e = await Assert.ThrowsAsync<PostgresException>(() => app.ExecuteAsync(
            "INSERT INTO auditoria.bitacora (usuario_id, accion, entidad, entidad_id, hash) VALUES (@otro, 'FALSO', 'x', 'x', '\\x00'::bytea)",
            new { otro = yo.Id }, t));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
    }

    /// <summary>#769: «Cerrar sesiones» saca a la persona sin bloquearla; nadie cierra las suyas por aquí.</summary>
    [Fact]
    public async Task Rf_Adm_01_CerrarSesionesSinBloquear()
    {
        var (yo, cookie) = await Adm();
        var otro = await CrearUsuario(Rol.Ciudadano, await new Argon().Hashear(Contrasena.Nueva(Clave)));
        var una = await Sesion(otro.Id, false);
        var dos = await Sesion(otro.Id, false);
        var ruta = $"/api/v1/usuarios/{otro.Id}/sesiones";
        Assert.Equal(2, (await Get($"/api/v1/usuarios/{otro.Id}", cookie)).Cuerpo.GetProperty("sesiones_activas").GetInt64());
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("DELETE", ruta, await Sesion(yo.Id, false))).Estado); // sin segundo factor reciente
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", $"/api/v1/usuarios/{yo.Id}/sesiones", cookie)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("DELETE", "/api/v1/usuarios/999999999/sesiones", cookie)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", ruta, cookie)).Estado);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", una)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", dos)).Estado);
        var (_, d) = await Get($"/api/v1/usuarios/{otro.Id}", cookie);
        Assert.Equal(0, d.GetProperty("sesiones_activas").GetInt64());
        Assert.NotEqual("bloqueado", d.GetProperty("usuario").GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await Login(otro.Correo)); // puede volver a entrar
        var (_, b) = await Get($"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={otro.Id}&accion=cerrar_sesiones", cookie);
        Assert.Equal(yo.Id, Elementos(b).Single().GetProperty("usuario").GetProperty("id").GetInt64());
    }

    /// <summary>MIG-5 (#237): la baja cierra las sesiones, impide entrar, conserva el historial y devuelve al reparto los casos del Gestor.</summary>
    [Fact]
    public async Task Rf_Adm_01_BajaCierraSesionesConservaHistorialYLiberaCasos()
    {
        var (yo, cookie) = await Adm();
        var ges = await CrearUsuario(Rol.Gestor, await new Argon().Hashear(Contrasena.Nueva(Clave)));
        var suSesion = await Sesion(ges.Id, true);
        var (ciudadano, ciu) = await Escenario.ClienteCon(api, Rol.Ciudadano);
        var (_, predio) = await Escenario.Predio(await Escenario.PersonaDe(ciu));
        var alta = await ciudadano.PostAsync(new Uri("/api/v1/tramites", UriKind.Relative), System.Net.Http.Json.JsonContent.Create(new { tipo = "cedula", predio }));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var folio = (await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folio").GetString()!;
        await Escenario.Sql(
            "UPDATE tramites.tramite SET estado = 'en_revision', asignado_a = @ges, asignado_en = now() WHERE folio = @folio", new { ges = ges.Id, folio });

        var baja = $"/api/v1/usuarios/{ges.Id}/baja";
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{yo.Id}/baja", cookie, new { motivo = "probar la autobaja" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", baja, cookie, new { motivo = " x " })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", baja, await Sesion(yo.Id, false), new { motivo = "sin segundo factor" })).Estado);
        var motivo = $"Dejó de laborar en Catastro {Guid.CreateVersion7():N}";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", baja, cookie, new { motivo })).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", baja, cookie, new { motivo })).Estado);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", suSesion)).Estado);
        Assert.NotEqual(HttpStatusCode.NoContent, await Login(ges.Correo));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{ges.Id}/desbloquear", cookie)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("PATCH", $"/api/v1/usuarios/{ges.Id}", cookie, new { celular = "2291234567" })).Estado);
        // La cuenta y su historial siguen ahí; el caso volvió al reparto con su movimiento.
        Assert.Equal(1, await Escenario.Escalar<int>("SELECT count(*)::int FROM seguridad.usuario WHERE usuario_id = @id AND estado = 'baja'", new { id = ges.Id }));
        Assert.Null(await Escenario.Escalar<long?>("SELECT asignado_a FROM tramites.tramite WHERE folio = @folio", new { folio }));
        Assert.Equal(1, await Escenario.Escalar<int>(
            "SELECT count(*)::int FROM tramites.caso_movimiento m JOIN tramites.tramite t USING (tramite_id) WHERE t.folio = @folio AND m.tipo = 'liberar' AND m.de = @ges",
            new { folio, ges = ges.Id }));
        var (_, b) = await Get($"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={ges.Id}&accion=baja", cookie);
        Assert.Equal(1, b.GetProperty("total").GetInt64());
        Assert.Equal(motivo, Elementos(b).Single().GetProperty("cambios")[0].GetProperty("nuevo").GetString());
    }

    /// <summary>MIG-5 (#237): el Administrador corrige el nombre y el celular; el celular vuelve a quedar sin verificar y el cambio va a la bitácora.</summary>
    [Fact]
    public async Task Rf_Adm_01_EditarDatosDeUnaCuenta()
    {
        var (_, cookie) = await Adm();
        var otro = await CrearUsuario(Rol.Gestor);
        await Escenario.Sql("UPDATE seguridad.usuario SET celular_verificado_en = now() WHERE usuario_id = @id", new { id = otro.Id });
        var ruta = $"/api/v1/usuarios/{otro.Id}";
        var (e, p) = await Pedir("PATCH", ruta, cookie, new { nombre = "Ana", celular = "123" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e);
        Assert.True(p.GetProperty("campos").TryGetProperty("primer_apellido", out _) && p.GetProperty("campos").TryGetProperty("celular", out _), p.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PATCH", ruta, cookie, new { })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PATCH", ruta, cookie, new { nombre = " Ana María ", primer_apellido = "Lara", segundo_apellido = "", celular = "229 555 0101" })).Estado);
        var datos = await Escenario.Escalar<string>(
            """
            SELECT concat_ws('|', p.nombres, p.apellido_paterno, coalesce(p.apellido_materno, '-'), u.celular, u.celular_verificado_en IS NOT NULL)
              FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @id
            """,
            new { id = otro.Id });
        Assert.Equal("ANA MARÍA|LARA|-|+522295550101|f", datos);
        // #632: guardar lo mismo no deja otro evento, y en un nombre no caben HTML ni emoji.
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PATCH", ruta, cookie, new { nombre = "Ana maría", primer_apellido = "Lara", segundo_apellido = "", celular = "229 555 0101" })).Estado);
        foreach (var malo in new[] { "<b>Ana</b>", "Ana 😀" })
        {
            var (em, pm) = await Pedir("PATCH", ruta, cookie, new { nombre = malo, primer_apellido = "Lara" });
            Assert.True(em == HttpStatusCode.UnprocessableEntity && pm.GetProperty("campos").TryGetProperty("nombre", out _), pm.ToString());
        }
        var (_, b) = await Get($"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={otro.Id}&accion=editar_datos", cookie);
        Assert.Equal(1, b.GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("PATCH", ruta, await Sesion(otro.Id, true), new { celular = "2295550102" })).Estado);
    }

    /// <summary>RF-ADM-02: la bitácora resume los cambios sin mostrar hashes ni secretos TOTP.</summary>
    [Fact]
    public async Task Rf_Adm_02_BitacoraOcultaSecretos()
    {
        var (yo, cookie) = await Adm();
        var hash = $"$argon2id$v=19$prueba{Guid.CreateVersion7():N}";
        var otro = await CrearUsuario(Rol.Director, hash);
        await Escenario.Sql("UPDATE seguridad.usuario SET totp_secreto_cifrado = decode('cafebabe0123', 'hex') WHERE usuario_id = @id", new { id = otro.Id });
        var suSesion = await Sesion(otro.Id, true);
        await Escenario.Sql(
            "INSERT INTO seguridad.codigo_recuperacion (usuario_id, codigo_hash) VALUES (@id, decode(repeat('ab', 32), 'hex'))", new { id = otro.Id });
        var totp = $"/api/v1/usuarios/{otro.Id}/totp";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", totp, cookie)).Estado);
        // RF-CTA-15 (#889): sus códigos de recuperación se van con la app autenticadora.
        Assert.Equal(0L, await Escenario.Escalar<long>("SELECT count(*) FROM seguridad.codigo_recuperacion WHERE usuario_id = @id", new { id = otro.Id }));
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", totp, cookie)).Estado);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/v1/sesiones/actual", suSesion)).Estado);
        var (e, b) = await Get($"/api/v1/bitacora?entidad=seguridad.usuario&entidad_id={otro.Id}&por_pagina=100", cookie);
        Assert.Equal(HttpStatusCode.OK, e);
        SinSecretos(b, hash, "cafebabe", "argon2");
        var eventos = Elementos(b).ToList();
        static JsonElement Campo(JsonElement ev, string c) => ev.GetProperty("cambios").EnumerateArray().First(x => x.GetProperty("campo").GetString() == c);
        Assert.Equal("[protegido]", Campo(eventos.First(x => x.GetProperty("accion").GetString() == "INSERT"), "password_hash").GetProperty("nuevo").GetString());
        var reinicio = eventos.First(x => x.GetProperty("accion").GetString() == "UPDATE"
            && x.GetProperty("usuario").ValueKind == JsonValueKind.Object && x.GetProperty("usuario").GetProperty("id").GetInt64() == yo.Id);
        var t = Campo(reinicio, "totp_secreto_cifrado");
        Assert.Equal(("[protegido]", JsonValueKind.Null), (t.GetProperty("anterior").GetString(), t.GetProperty("nuevo").ValueKind));
        Assert.Equal(JsonValueKind.String, reinicio.GetProperty("request_id").ValueKind);
        Assert.Equal(1, reinicio.GetProperty("cambios").GetArrayLength()); // solo lo que cambió
        Assert.Contains(eventos, x => x.GetProperty("accion").GetString() == "REINICIAR_TOTP");
        Assert.Contains(Elementos((await Get("/api/v1/bitacora/entidades", cookie)).Cuerpo), x => x.GetString() == "seguridad.usuario");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Get("/api/v1/bitacora?desde=2026-02-01&hasta=2026-01-01", cookie)).Estado);
    }

    /// <summary>Registro de solicitudes: filtros por método y clase de código, sin IP ni agente.</summary>
    [Fact]
    public async Task RegistroDeSolicitudesFiltraPorMetodoYClase()
    {
        var (yo, cookie) = await Adm();
        var ruta = $"/api/v1/prueba/{Guid.CreateVersion7():N}";
        foreach (var estado in new short[] { 503, 200 })
        {
            await Escenario.Sql(
                """
                INSERT INTO auditoria.registro_solicitud
                  (request_id, usuario_id, rol, metodo, ruta, estado, duracion_ms, ip, agente_usuario, ocurrido_en)
                VALUES (@req, @u, 'ADM', 'PATCH', @ruta, @estado, 15, '10.1.2.3', 'agente-secreto', now())
                """,
                new { req = Guid.CreateVersion7(), u = yo.Id, ruta, estado });
        }
        var (e, r) = await Get($"/api/v1/solicitudes?metodo=patch&estado_http=5xx&usuario={yo.Id}", cookie);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal(1, r.GetProperty("total").GetInt64());
        var s = Elementos(r).Single();
        Assert.Equal((ruta, 503), (s.GetProperty("ruta").GetString(), s.GetProperty("estado_http").GetInt32()));
        Assert.Equal(yo.Correo, s.GetProperty("usuario").GetProperty("correo").GetString());
        SinSecretos(r, "10.1.2.3", "agente-secreto");
        var (e2, p) = await Get("/api/v1/solicitudes?estado_http=9xx", cookie);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e2);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("estado_http").ValueKind);
        // El panel del administrador trae todos los bloques.
        var (e3, panel) = await Get("/api/v1/panel/resumen", cookie);
        Assert.Equal(HttpStatusCode.OK, e3);
        Assert.Equal(30, panel.GetProperty("usuarios").GetProperty("altas_30_dias").GetArrayLength());
        Assert.Contains(panel.GetProperty("usuarios").GetProperty("por_rol_estado").EnumerateArray(), c => c.GetProperty("rol").GetString() == "ADM");
        Assert.True(panel.GetProperty("solicitudes_24h").GetProperty("errores_5xx").GetInt64() >= 1);
        Assert.Equal(JsonValueKind.Number, panel.GetProperty("solicitudes_24h").GetProperty("p95_ms").ValueKind);
        Assert.Equal(JsonValueKind.Array, panel.GetProperty("bitacora_7_dias").ValueKind);
    }

    /// <summary>RF-ADM-01: una tarifa nueva cierra la anterior sin tocar su monto; la página pública lee la vigente.</summary>
    [Fact]
    public async Task Rf_Adm_01_TarifaNuevaConservaHistorial()
    {
        var (_, cookie) = await Adm();
        var concepto = $"Alta de predio {Guid.CreateVersion7():N}";
        await using var c = Dueno();
        var anterior = await c.ExecuteScalarAsync<long>(
            "INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia) VALUES ('alta', @concepto, 100.00, daterange('2026-01-01', NULL)) RETURNING tarifa_id",
            new { concepto });
        // Misma fecha legal que usa la API (UTC−6).
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        string F(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        object Nueva(string monto, DateOnly desde) => new { tipo_tramite = "alta", concepto, monto, vigente_desde = F(desde) };
        var (e, creada) = await Pedir("POST", "/api/v1/tarifas", cookie, Nueva("150.50", hoy));
        Assert.Equal(HttpStatusCode.Created, e);
        Assert.Equal(("150.50", true, JsonValueKind.Null), (creada.GetProperty("monto").GetString(), creada.GetProperty("vigente").GetBoolean(), creada.GetProperty("vigencia_hasta").ValueKind));
        var versiones = Elementos((await Get("/api/v1/tarifas?tipo_tramite=alta&por_pagina=100", cookie)).Cuerpo)
            .Where(t => t.GetProperty("concepto").GetString() == concepto).ToList();
        Assert.Equal(2, versiones.Count); // el historial se conserva
        Assert.Equal("150.50", versiones[0].GetProperty("monto").GetString());
        Assert.Equal(anterior, versiones[1].GetProperty("id").GetInt64());
        Assert.Equal("100.00", versiones[1].GetProperty("monto").GetString()); // el monto anterior no se toca
        Assert.Equal(F(hoy.AddDays(-1)), versiones[1].GetProperty("vigencia_hasta").GetString());
        Assert.False(versiones[1].GetProperty("vigente").GetBoolean());

        var (e2, publicas) = await Pedir("GET", "/api/v1/tarifas/vigentes", null);
        Assert.Equal(HttpStatusCode.OK, e2);
        Assert.Equal("150.50", Elementos(publicas).Single(t => t.GetProperty("concepto").GetString() == concepto).GetProperty("monto").GetString());
        Assert.Contains(Elementos(publicas), t => t.GetProperty("tipo_tramite").GetString() == "cedula" && t.GetProperty("monto").GetString() == "969.98");

        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/tarifas", cookie, Nueva("160.00", hoy))).Estado); // dos versiones el mismo día
        var (e3, p) = await Pedir("POST", "/api/v1/tarifas", cookie, new { tipo_tramite = "nada", concepto = " ", monto = "1.005", vigente_desde = "2020-01-01" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("tipo_tramite").ValueKind);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("monto").ValueKind);
        (e3, p) = await Pedir("POST", "/api/v1/tarifas", cookie, Nueva("1.00", hoy.AddDays(-1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("vigente_desde").ValueKind);
        // JES-4 (#244): en UMA no se publica (no se podría cobrar en línea).
        (e3, p) = await Pedir("POST", "/api/v1/tarifas", cookie, new { tipo_tramite = "alta", concepto, monto = "10.00", unidad_cobro = "UMA", vigente_desde = F(hoy.AddDays(1)) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, e3);
        Assert.Equal(JsonValueKind.String, p.GetProperty("campos").GetProperty("unidad_cobro").ValueKind);
        // Ni siquiera el dueño de las tablas edita un monto publicado.
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("UPDATE catalogo.tarifa SET monto = 1 WHERE tarifa_id = @anterior", new { anterior }));

        // Catálogos: lista con conteos y tabla genérica.
        var (e4, cats) = await Get("/api/v1/catalogos", cookie);
        Assert.Equal((HttpStatusCode.OK, 8L), (e4, cats.GetProperty("total").GetInt64()));
        var (e5, tabla) = await Get("/api/v1/catalogos/tarifa?por_pagina=1", cookie);
        Assert.Equal(HttpStatusCode.OK, e5);
        Assert.Equal("tarifa_id", tabla.GetProperty("columnas")[0].GetString());
        Assert.Single(Elementos(tabla));
        Assert.True(tabla.GetProperty("total").GetInt64() >= 3);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/api/v1/catalogos/usuario", cookie)).Estado);
    }

    /// <summary>
    /// #625: una versión que todavía no entra en vigor se cancela y la anterior recupera su vigencia; una sin fin se
    /// cierra para dejar de cobrarla; el mismo concepto con otras mayúsculas es el mismo; un monto enorme es 422.
    /// Todo con fechas futuras o pasadas: nada de esto queda vigente hoy para no cambiar el cobro de otras pruebas.
    /// </summary>
    [Fact]
    public async Task Rf_Adm_01_TarifaFuturaSeCancelaYUnConceptoSeCierra()
    {
        var (_, cookie) = await Adm();
        var concepto = $"Revisión de plano {Guid.CreateVersion7():N}";
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        string F(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        async Task<long> Publicar(string texto, string monto, DateOnly desde)
        {
            var (e, t) = await Pedir("POST", "/api/v1/tarifas", cookie, new { tipo_tramite = "alta", concepto = texto, monto, vigente_desde = F(desde) });
            Assert.True(e == HttpStatusCode.Created, t.ToString());
            Assert.Equal(concepto, t.GetProperty("concepto").GetString()); // con la forma ya registrada
            return t.GetProperty("id").GetInt64();
        }
        async Task<List<(long Id, string? Hasta)>> Versiones() =>
            [.. Elementos((await Get("/api/v1/tarifas?tipo_tramite=alta&por_pagina=100", cookie)).Cuerpo)
                .Where(t => t.GetProperty("concepto").GetString() == concepto)
                .Select(t => (t.GetProperty("id").GetInt64(), t.GetProperty("vigencia_hasta").GetString()))];

        var primera = await Publicar(concepto, "100.00", hoy.AddDays(5));
        // El mismo concepto con otras mayúsculas y espacios es una versión más, no un renglón nuevo en el cobro.
        var segunda = await Publicar($"  {concepto.ToUpperInvariant()} ", "120.00", hoy.AddDays(20));
        Assert.Equal([(segunda, null), (primera, F(hoy.AddDays(19)))], await Versiones());

        // Cancelar la que aún no entra: la primera vuelve a quedar sin fin.
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", $"/api/v1/tarifas/{segunda}", cookie)).Estado);
        Assert.Equal([(primera, (string?)null)], await Versiones());
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("DELETE", $"/api/v1/tarifas/{segunda}", cookie)).Estado);

        // Cerrar: después del último día deja de cobrarse; no se cierra dos veces ni antes de que empiece.
        var fin = $"/api/v1/tarifas/{primera}/fin";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", fin, cookie, new { ultimo_dia = F(hoy.AddDays(-1)) })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", fin, cookie, new { ultimo_dia = F(hoy.AddDays(4)) })).Estado);
        // #860: es la última versión; sin la confirmación de que el concepto se retira, no se cierra.
        var (er, pr) = await Pedir("POST", fin, cookie, new { ultimo_dia = F(hoy.AddDays(9)) });
        Assert.True(er == HttpStatusCode.UnprocessableEntity && pr.GetProperty("campos").TryGetProperty("retirar", out _), pr.ToString());
        Assert.Equal([(primera, (string?)null)], await Versiones());
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", fin, cookie, new { ultimo_dia = F(hoy.AddDays(9)), retirar = true })).Estado);
        Assert.Equal([(primera, F(hoy.AddDays(9)))], await Versiones());
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", fin, cookie, new { ultimo_dia = F(hoy.AddDays(12)) })).Estado);

        // Una que ya entró en vigor no se cancela.
        await using var c = Dueno();
        var pasada = await c.ExecuteScalarAsync<long>(
            "INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia) VALUES ('alta', @concepto, 1.00, daterange('2026-01-01', '2026-01-02')) RETURNING tarifa_id",
            new { concepto = $"{concepto} pasada" });
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", $"/api/v1/tarifas/{pasada}", cookie)).Estado);

        // Un monto que no cabe es 422, no 500.
        var (em, pm) = await Pedir("POST", "/api/v1/tarifas", cookie, new { tipo_tramite = "alta", concepto, monto = "99999999999999999999.99", vigente_desde = F(hoy.AddDays(40)) });
        Assert.True(em == HttpStatusCode.UnprocessableEntity && pm.GetProperty("campos").TryGetProperty("monto", out _), pm.ToString());

        // Sin el permiso de catálogos, nada.
        var ges = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("DELETE", $"/api/v1/tarifas/{primera}", ges)).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", fin, ges, new { ultimo_dia = F(hoy.AddDays(9)) })).Estado);
    }

    /// <summary>
    /// #860: una versión programada se corrige en su lugar (monto y primer día) y la anterior se ajusta; la lista por
    /// concepto da un renglón con la programada y el historial filtra por concepto. Lo vigente no se toca, ni por la API
    /// ni directo en la base, y la corrección queda en la bitácora. Todo con fechas futuras para no cambiar el cobro.
    /// </summary>
    [Fact]
    public async Task Rf_Adm_01_TarifaProgramadaSeEditaEnSuLugar()
    {
        var (_, cookie) = await Adm();
        var concepto = $"Copia de plano {Guid.CreateVersion7():N}";
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        string F(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        async Task<long> Publicar(string monto, DateOnly desde)
        {
            var (e, t) = await Pedir("POST", "/api/v1/tarifas", cookie, new { tipo_tramite = "alta", concepto, monto, vigente_desde = F(desde) });
            Assert.True(e == HttpStatusCode.Created, t.ToString());
            return t.GetProperty("id").GetInt64();
        }
        async Task<List<(long Id, string Monto, string Desde, string? Hasta)>> Historial() =>
            [.. Elementos((await Get($"/api/v1/tarifas?concepto={Uri.EscapeDataString(concepto.ToUpperInvariant())}&por_pagina=100", cookie)).Cuerpo)
                .Select(t => (t.GetProperty("id").GetInt64(), t.GetProperty("monto").GetString()!, t.GetProperty("vigencia_desde").GetString()!, t.GetProperty("vigencia_hasta").GetString()))];
        async Task<(HttpStatusCode, JsonElement)> Editar(long id, string monto, DateOnly desde) =>
            await Pedir("PUT", $"/api/v1/tarifas/{id}", cookie, new { monto, vigente_desde = F(desde) });

        var primera = await Publicar("100.00", hoy.AddDays(5));
        var segunda = await Publicar("120.00", hoy.AddDays(20));

        // Adelantarla: la anterior termina un día antes del nuevo inicio. Sigue habiendo dos versiones.
        var (e1, t1) = await Editar(segunda, "130.00", hoy.AddDays(15));
        Assert.True(e1 == HttpStatusCode.OK, t1.ToString());
        Assert.Equal(("130.00", F(hoy.AddDays(15))), (t1.GetProperty("monto").GetString(), t1.GetProperty("vigencia_desde").GetString()));
        Assert.Equal([(segunda, "130.00", F(hoy.AddDays(15)), null), (primera, "100.00", F(hoy.AddDays(5)), F(hoy.AddDays(14)))], await Historial());
        // Atrasarla: la anterior se alarga.
        Assert.Equal(HttpStatusCode.OK, (await Editar(segunda, "130.00", hoy.AddDays(25))).Item1);
        Assert.Equal(F(hoy.AddDays(24)), (await Historial())[1].Hasta);

        // Entre la anterior y la siguiente, y nunca en el pasado.
        var (e2, p2) = await Editar(segunda, "130.00", hoy.AddDays(5));
        Assert.True(e2 == HttpStatusCode.UnprocessableEntity && p2.GetProperty("campos").TryGetProperty("vigente_desde", out _), p2.ToString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Editar(primera, "100.00", hoy.AddDays(25))).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Editar(primera, "100.00", hoy.AddDays(-1))).Item1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Editar(primera, "1.005", hoy.AddDays(6))).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Editar(primera, "95.00", hoy.AddDays(2))).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Editar(long.MaxValue, "1.00", hoy.AddDays(2))).Item1);

        // Un renglón por concepto: hoy todavía no tiene precio; la programada es la primera.
        var (ec, conceptos) = await Pedir("GET", "/api/v1/tarifas/conceptos?tipo_tramite=alta", cookie);
        Assert.Equal(HttpStatusCode.OK, ec);
        var renglon = Elementos(conceptos).Single(c => c.GetProperty("concepto").GetString() == concepto);
        Assert.Equal(JsonValueKind.Null, renglon.GetProperty("vigente").ValueKind);
        Assert.Equal((primera, 2, JsonValueKind.Null), (renglon.GetProperty("programada").GetProperty("id").GetInt64(), renglon.GetProperty("versiones").GetInt32(), renglon.GetProperty("ultimo_dia").ValueKind));

        // La corrección queda en la bitácora.
        Assert.True(await Escenario.Escalar<long>(
            "SELECT count(*) FROM auditoria.bitacora WHERE entidad = 'catalogo.tarifa' AND entidad_id = @id::text AND accion = 'UPDATE'", new { id = segunda }) >= 2);

        // Lo que ya entró en vigor no se edita: 409 por la API y error del trigger directo en la base.
        await using var c = Dueno();
        var pasada = await c.ExecuteScalarAsync<long>(
            "INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia) VALUES ('alta', @concepto, 1.00, daterange('2026-01-01', '2026-01-02')) RETURNING tarifa_id",
            new { concepto = $"{concepto} pasada" });
        Assert.Equal(HttpStatusCode.Conflict, (await Editar(pasada, "2.00", hoy.AddDays(30))).Item1);
        var trigger = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("UPDATE catalogo.tarifa SET monto = 2 WHERE tarifa_id = @pasada", new { pasada }));
        Assert.Equal("P0007", trigger.SqlState);
        trigger = await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(
            "UPDATE catalogo.tarifa SET vigencia = daterange('2026-01-01', upper(vigencia)) WHERE tarifa_id = @segunda", new { segunda }));
        Assert.Equal("P0007", trigger.SqlState); // una programada no se mueve al pasado

        // Sin el permiso de catálogos, nada.
        var ges = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("PUT", $"/api/v1/tarifas/{segunda}", ges, new { monto = "1.00", vigente_desde = F(hoy.AddDays(30)) })).Estado);
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("GET", "/api/v1/tarifas/conceptos", ges)).Estado);
    }

    /// <summary>RF-ADM-01: alta de personal sin contraseña utilizable; el enlace del correo la fija.</summary>
    [Fact]
    public async Task Rf_Adm_01_AltaDePersonalConInvitacion()
    {
        var (_, c) = await Adm();
        var ven = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        var correo = $"{Guid.CreateVersion7():N}@coatzacoalcos.gob.mx";
        object Cuerpo(string rol, string curp) => new { nombre = "Luis", primer_apellido = "Ramírez", curp, correo, celular = "921 123 4567", rol };
        var curp = Escenario.CurpUnica().Valor;
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/usuarios", ven, Cuerpo("DIR", curp))).Estado);
        var (e, j) = await Pedir("POST", "/api/v1/usuarios", c, Cuerpo("CIU", curp));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, JsonValueKind.String), (e, j.GetProperty("campos").GetProperty("rol").ValueKind));
        (e, j) = await Pedir("POST", "/api/v1/usuarios", c, Cuerpo("DIR", "MAL"));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, JsonValueKind.String), (e, j.GetProperty("campos").GetProperty("curp").ValueKind));
        (e, j) = await Pedir("POST", "/api/v1/usuarios", c, Cuerpo("DIR", curp));
        Assert.Equal(HttpStatusCode.Created, e);
        var id = j.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/usuarios", c, Cuerpo("DIR", curp))).Estado);
        await using var d = Dueno();
        var (rol, estado, verificado) = await d.QuerySingleAsync<(string, string, bool)>(
            "SELECT r.clave::text, u.estado::text, u.correo_verificado_en IS NOT NULL FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = @id",
            new { id });
        Assert.Equal(("DIR", "verificada", true), (rol.Trim(), estado, verificado));
        // Invitación: token de 72 h y correo en la cola.
        Assert.True(await d.ExecuteScalarAsync<double>("SELECT extract(epoch FROM expira - now()) / 3600 FROM seguridad.token_un_uso WHERE usuario_id = @id", new { id }) > 71.0);
        Assert.Equal(1, await d.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo", new { correo }));
    }

    /// <summary>
    /// #869 (RF-ADM-01): el personal invitado sale con su invitación pendiente y su celular; el ADM la reenvía (el enlace
    /// anterior queda anulado). Usado el enlace, ya no hay invitación que reenviar.
    /// </summary>
    [Fact]
    public async Task Rf_Adm_01_InvitacionPendienteYReenvio()
    {
        var (_, c) = await Adm();
        var ges = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        var correo = $"{Guid.CreateVersion7():N}@coatzacoalcos.gob.mx";
        var (e, j) = await Pedir("POST", "/api/v1/usuarios", c,
            new { nombre = "Ana", primer_apellido = "Ruiz", curp = Escenario.CurpUnica().Valor, correo, celular = "921 123 4567", rol = "GES" });
        Assert.Equal(HttpStatusCode.Created, e);
        var id = j.GetProperty("id").GetInt64();

        var (_, detalle) = await Get($"/api/v1/usuarios/{id}", c);
        Assert.Equal("+529211234567", detalle.GetProperty("celular").GetString());
        var vence = detalle.GetProperty("invitacion_vence").GetDateTimeOffset();
        Assert.InRange((vence - DateTimeOffset.UtcNow).TotalHours, 71, 73);

        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", $"/api/v1/usuarios/{id}/invitacion", ges)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", $"/api/v1/usuarios/{id}/invitacion", c)).Estado);
        await using var d = Dueno();
        Assert.Equal((2L, 1L), await d.QuerySingleAsync<(long, long)>(
            """
            SELECT count(*), count(*) FILTER (WHERE anulado_en IS NULL AND usado_en IS NULL)
              FROM seguridad.token_un_uso WHERE usuario_id = @id AND proposito = 'recuperar_password'
            """,
            new { id }));
        Assert.Equal(2, await d.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE tipo = 'enviar_correo' AND payload->>'para' = @correo", new { correo }));

        // Ya eligió su contraseña: no hay invitación pendiente.
        await d.ExecuteAsync("UPDATE seguridad.token_un_uso SET usado_en = now() WHERE usuario_id = @id AND anulado_en IS NULL", new { id });
        (_, detalle) = await Get($"/api/v1/usuarios/{id}", c);
        Assert.Equal(JsonValueKind.Null, detalle.GetProperty("invitacion_vence").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", $"/api/v1/usuarios/{id}/invitacion", c)).Estado);

        // Una cuenta demo (sin invitación) tampoco tiene nada que reenviar.
        var sinInvitacion = (await CrearUsuario(Rol.Gestor)).Id;
        (_, detalle) = await Get($"/api/v1/usuarios/{sinInvitacion}", c);
        Assert.Equal(JsonValueKind.Null, detalle.GetProperty("invitacion_vence").ValueKind);
    }

    /// <summary>#632: la paginación fuera de rango y un filtro que no es número se señalan en su campo.</summary>
    [Fact]
    public async Task Rf_Adm_01_LosFiltrosInvalidosDicenSuCampo()
    {
        var (_, c) = await Adm();
        var ges = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        foreach (var (ruta, quien, campo) in new[]
        {
            ("/api/v1/trabajos?pagina=0", c, "pagina"), ("/api/v1/trabajos?por_pagina=0", c, "por_pagina"), ("/api/v1/tramites?gestor=abc", ges, "gestor"),
        })
        {
            var (e, p) = await Get(ruta, quien);
            Assert.True(e == HttpStatusCode.UnprocessableEntity && p.GetProperty("campos").TryGetProperty(campo, out _), $"{ruta}: {e} {p}");
        }
    }

    /// <summary>#631: bloquear, desbloquear, reiniciar el segundo factor y borrar un rol piden un segundo factor reciente.</summary>
    [Fact]
    public async Task Rf_Cta_08_AdministrarCuentasPideSegundoFactorReciente()
    {
        var (yo, c) = await Adm();
        await Escenario.Sql("UPDATE seguridad.sesion SET mfa_en = now() - interval '31 minutes' WHERE usuario_id = @id", new { id = yo.Id });
        var id = (await CrearUsuario(Rol.Gestor)).Id;
        foreach (var (metodo, ruta, cuerpo) in new (string, string, object?)[]
        {
            ("POST", $"/api/v1/usuarios/{id}/bloquear", new { motivo = "Prueba de bloqueo" }), ("POST", $"/api/v1/usuarios/{id}/desbloquear", null),
            ("POST", $"/api/v1/usuarios/{id}/invitacion", null),
            ("DELETE", $"/api/v1/usuarios/{id}/totp", null), ("DELETE", $"/api/v1/usuarios/{id}/efirma", null), ("DELETE", "/api/v1/roles/GES_X", null),
        })
        {
            var (e, p) = await Pedir(metodo, ruta, c, cuerpo);
            Assert.True(e == HttpStatusCode.Forbidden && p.GetProperty("type").GetString() == "segundo-factor-reciente", $"{metodo} {ruta}: {e} {p}");
        }
    }

    /// <summary>#631: la bitácora no guarda el hash de la contraseña ni el secreto del segundo factor, pero dice que cambiaron.</summary>
    [Fact]
    public async Task Rf_Adm_02_LaBitacoraNoGuardaSecretos()
    {
        var u = await CrearUsuario(Rol.Ciudadano);
        await Escenario.Sql("UPDATE seguridad.usuario SET password_hash = 'otro-hash', totp_secreto_cifrado = '\\x01' WHERE usuario_id = @id", new { id = u.Id });
        var filas = await Escenario.Escalar<string>(
            """
            SELECT string_agg(valor_anterior::text || valor_nuevo::text, ' ' ORDER BY bitacora_id DESC) FROM auditoria.bitacora
             WHERE entidad = 'seguridad.usuario' AND entidad_id = @id::text AND accion = 'UPDATE'
            """,
            new { id = u.Id });
        Assert.DoesNotContain("argon2", filas!, StringComparison.Ordinal);
        Assert.DoesNotContain("otro-hash", filas!, StringComparison.Ordinal);
        Assert.Contains("[protegido: cambió]", filas!, StringComparison.Ordinal);
    }

    /// <summary>RF-ADM-01: días inhábiles, tipos de documento y requisitos editables, con bitácora.</summary>
    [Fact]
    public async Task Rf_Adm_01_CatalogosEditables()
    {
        var (_, c) = await Adm();
        var ven = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        // Fecha futura única por corrida (la tabla es compartida entre pruebas).
        var lunes = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(400 + Random.Shared.Next(240)); // dentro de los dos años; sin cruzarse con la de periodos (644 a 720)
        lunes = lunes.AddDays(1 - (int)lunes.DayOfWeek);
        var fecha = lunes.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var sabado = lunes.AddDays(5).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (es, ps) = await Pedir("POST", "/api/v1/catalogos/dia_inhabil", c, new { fecha = sabado, motivo = "Sábado" });
        Assert.True(es == HttpStatusCode.UnprocessableEntity && ps.GetProperty("campos").TryGetProperty("fecha", out _), ps.ToString());
        var dia = new { fecha, motivo = "Fiesta patronal" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", "/api/v1/catalogos/dia_inhabil", ven, dia)).Estado);
        // #769: primero el permiso y después el cuerpo; un cuerpo inválido no le dice 422 a quien no administra.
        var malo = new { clave = "X", nombre = "x", aplica_a = "nada", requiere_ambos_lados = false };
        foreach (var (metodo, ruta, cuerpo) in new (string, string, object?)[]
        {
            ("POST", "/api/v1/catalogos/dia_inhabil", new { fecha = sabado, motivo = "" }),
            ("DELETE", "/api/v1/catalogos/dia_inhabil/no-es-fecha", null),
            ("POST", "/api/v1/catalogos/tipo_documento", malo),
            ("PUT", "/api/v1/catalogos/tipo_documento/X", malo),
            ("PUT", "/api/v1/catalogos/requisito_tramite", new { tipo_tramite = "nada", documento = "", obligatorio = true }),
            ("DELETE", "/api/v1/catalogos/requisito_tramite/nada/X", null),
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Pedir(metodo, ruta, ven, cuerpo)).Estado);
        }
        var ayer = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/catalogos/dia_inhabil", c, new { fecha = ayer, motivo = "Tarde" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/catalogos/dia_inhabil", c, dia)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/catalogos/dia_inhabil", c, dia)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", $"/api/v1/catalogos/dia_inhabil/{fecha}", c)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", $"/api/v1/catalogos/dia_inhabil/{ayer}", c)).Estado);

        var clave = $"DOC_{Guid.CreateVersion7():N}"[..16].ToUpperInvariant();
        var (en, pn) = await Pedir("POST", "/api/v1/catalogos/tipo_documento", c, new
        {
            clave,
            nombre = (await Escenario.Escalar<string>("SELECT nombre FROM catalogo.tipo_documento WHERE clave = 'INE'"))!.ToUpperInvariant(),
            aplica_a = "ambas",
            requiere_ambos_lados = false,
        });
        Assert.True(en == HttpStatusCode.UnprocessableEntity && pn.GetProperty("campos").TryGetProperty("nombre", out _), pn.ToString());
        var tipo = new { clave, nombre = $"Comprobante {clave}", aplica_a = "ambas", requiere_ambos_lados = false, vigencia_dias = 90 };
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("POST", "/api/v1/catalogos/tipo_documento", c, tipo)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/catalogos/tipo_documento", c, tipo)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", $"/api/v1/catalogos/tipo_documento/{clave}", c,
            new { nombre = $"Comprobante de domicilio reciente {clave}", aplica_a = "fisica", requiere_ambos_lados = false, validador = "nada" })).Estado); // validador desconocido
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", $"/api/v1/catalogos/tipo_documento/{clave}", c,
            new { nombre = $"Comprobante de domicilio reciente {clave}", aplica_a = "fisica", requiere_ambos_lados = false })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", "/api/v1/catalogos/requisito_tramite", c,
            new { tipo_tramite = "no_adeudo", documento = clave, obligatorio = false, condicion = "Si el domicilio cambió" })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/catalogos/requisito_tramite", c,
            new { tipo_tramite = "no_adeudo", documento = "NO_EXISTE", obligatorio = true })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", $"/api/v1/catalogos/requisito_tramite/no_adeudo/{clave}", c)).Estado);
        Assert.Equal(HttpStatusCode.NotFound, (await Pedir("DELETE", $"/api/v1/catalogos/requisito_tramite/no_adeudo/{clave}", c)).Estado);
        // Cada cambio quedó en la bitácora: alta y baja del día, alta y cambio del tipo.
        await using var d = Dueno();
        Assert.Equal(4, await d.ExecuteScalarAsync<long>(
            """
            SELECT count(*) FROM auditoria.bitacora
             WHERE (entidad = 'catalogo.dia_inhabil' AND entidad_id = @fecha) OR (entidad = 'catalogo.tipo_documento' AND entidad_id = @clave)
            """,
            new { fecha, clave }));
    }

    /// <summary>#929: un periodo se guarda día por día (solo lunes a viernes), con un evento de bitácora, y los plazos lo saltan.</summary>
    [Fact]
    public async Task Rf_Adm_01_PeriodoInhabilSaltaLosPlazos()
    {
        var (_, c) = await Adm();
        var ges = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Dos semanas de lunes a viernes, lejos de hoy y de las demás pruebas.
        var lunes = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(650 + Random.Shared.Next(60)); // sin cruzarse con Rf_Adm_01 (400 a 639)
        lunes = lunes.AddDays(1 - (int)lunes.DayOfWeek);
        var hasta = lunes.AddDays(11); // viernes de la semana siguiente: 10 días hábiles
        var siguiente = hasta.AddDays(3); // lunes después del periodo
        var motivo = $"Vacaciones {Guid.CreateVersion7():N}"[..30];
        var cuerpo = new { desde = Iso(lunes), hasta = Iso(hasta), motivo };
        const string Ruta = "/api/v1/catalogos/dia_inhabil/periodo";

        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("POST", Ruta, ges, cuerpo)).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", Ruta, c, new { desde = Iso(lunes), hasta = Iso(lunes.AddDays(31)), motivo })).Estado); // 32 días
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", Ruta, c, new { desde = Iso(hasta), hasta = Iso(lunes), motivo })).Estado); // al revés
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", Ruta, c, new { desde = Iso(lunes.AddDays(5)), hasta = Iso(lunes.AddDays(6)), motivo })).Estado); // sábado y domingo
        var ayer = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", Ruta, c, new { desde = Iso(ayer), hasta = Iso(lunes), motivo })).Estado);

        await using var d = Dueno();
        const string Habiles = "SELECT tramites.dias_habiles_hasta(@f::date)";
        var antes = await d.ExecuteScalarAsync<int>(Habiles, new { f = Iso(siguiente) });
        try
        {
            var (e, r) = await Pedir("POST", Ruta, c, cuerpo);
            Assert.True(e == HttpStatusCode.Created, r.ToString());
            Assert.Equal(10, r.GetProperty("dias").GetArrayLength());
            Assert.Equal(Iso(lunes), r.GetProperty("dias")[0].GetString());
            Assert.Equal(Iso(hasta), r.GetProperty("dias")[9].GetString());
            Assert.Equal(10L, await d.ExecuteScalarAsync<long>("SELECT count(*) FROM catalogo.dia_inhabil WHERE motivo = @motivo", new { motivo }));
            // El plazo salta el periodo: 10 días hábiles menos entre hoy y el lunes siguiente.
            Assert.Equal(antes - 10, await d.ExecuteScalarAsync<int>(Habiles, new { f = Iso(siguiente) }));
            // Repetirlo no deja nada nuevo: 422, y sin un segundo evento.
            var (e2, p2) = await Pedir("POST", Ruta, c, cuerpo);
            Assert.True(e2 == HttpStatusCode.UnprocessableEntity && p2.GetProperty("campos").TryGetProperty("desde", out _), p2.ToString());
            // Un solo evento con el rango y los días agregados.
            var eventos = (await d.QueryAsync<(string Entidad, int Dias)>(
                """
                SELECT entidad_id, jsonb_array_length(valor_nuevo -> 'dias')
                  FROM auditoria.bitacora WHERE accion = 'AGREGAR_PERIODO' AND valor_nuevo ->> 'motivo' = @motivo
                """,
                new { motivo })).ToList();
            Assert.Equal([($"{Iso(lunes)}..{Iso(hasta)}", 10)], eventos);
        }
        finally
        {
            await d.ExecuteAsync("DELETE FROM catalogo.dia_inhabil WHERE motivo = @motivo", new { motivo });
        }
    }

    private static List<string> PermisosDe(JsonElement roles, string clave) =>
        [.. Elementos(roles).First(r => r.GetProperty("clave").GetString() == clave).GetProperty("permisos").EnumerateArray().Select(p => p.GetProperty("permiso").GetString()!)];

    [Fact]
    public async Task Rf_Adm_01_PermisosPorRol()
    {
        var (_, c) = await Adm();
        var ven = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        const string ruta = "/api/v1/roles/GES/permisos";
        Assert.Equal(HttpStatusCode.Forbidden, (await Pedir("PUT", ruta, ven, new { permisos = Array.Empty<string>() })).Estado);
        var (e, roles) = await Get("/api/v1/roles", c);
        Assert.Equal(HttpStatusCode.OK, e);
        var originales = PermisosDe(roles, "GES");
        var (e2, catalogo) = await Get("/api/v1/permisos", c);
        Assert.Equal(HttpStatusCode.OK, e2);
        Assert.True(catalogo.GetProperty("total").GetInt64() >= 10);
        // Separación de funciones y candado del ADM: 422 sin tocar nada.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/roles/ADM/permisos", c, new { permisos = PermisosDe(roles, "ADM").Append("cedula:firmar:todos") })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/roles/ADM/permisos", c, new { permisos = new[] { "bitacora:leer:todos" } })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", ruta, c, new { permisos = new[] { "no:existe:nada" } })).Estado);
        // #204: ni el GES ni el DIR de sistema reciben permisos de administrar.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", ruta, c, new { permisos = originales.Append("usuario:administrar:todos") })).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", ruta, c, new { permisos = originales.Append("pago:pagar:propios") })).Estado); // #815
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("PUT", "/api/v1/roles/DIR/permisos", c, new { permisos = PermisosDe(roles, "DIR").Append("trabajo:administrar:todos") })).Estado);
        // #863: el ciudadano y la persona moral no reciben ningún permiso del personal.
        foreach (var (rol, permiso) in new[] { ("CIU", "bitacora:leer:todos"), ("CIU", "predio:ver:todos"), ("MOR", "cedula:firmar:todos"), ("MOR", "tramite:solicitar:a_nombre") })
        {
            var (estado, problema) = await Pedir("PUT", $"/api/v1/roles/{rol}/permisos", c, new { permisos = PermisosDe(roles, rol).Append(permiso) });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, estado);
            Assert.Contains("Separación de funciones", problema.GetProperty("campos").GetProperty("permisos").GetString(), StringComparison.Ordinal);
        }
        // Agregar y devolver: solo se agrega para no estorbar a otras pruebas que usen GES.
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", ruta, c, new { permisos = originales.Append("bitacora:leer:todos") })).Estado);
        Assert.Contains("bitacora:leer:todos", PermisosDe((await Get("/api/v1/roles", c)).Cuerpo, "GES"));
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", ruta, c, new { permisos = originales })).Estado);
        await using var d = Dueno();
        Assert.True(await d.ExecuteScalarAsync<long>("SELECT count(*) FROM auditoria.bitacora WHERE accion = 'PERMISOS_ROL' AND entidad_id = 'GES'") >= 2);
    }

    /// <summary>RF-ADM-01: rol creado sobre una base. La base manda en RLS y flujo; los permisos, los suyos.</summary>
    [Fact]
    public async Task Rf_Adm_01_RolesCreados()
    {
        var (_, c) = await Adm();
        string clave;
        do
        {
            clave = new string([.. Enumerable.Range(0, 3).Select(_ => (char)('A' + Random.Shared.Next(26)))]);
        }
        while (EnumBd.TryParse<Rol>(clave, out _));
        object Cuerpo(string @base, string[] permisos) => new { clave = clave.ToLowerInvariant(), @base, nombre = "Supervisor de prueba", permisos };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("CIU", []))).Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("ADM", ["movimiento:autorizar:todos"]))).Estado); // separación de funciones
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("GES", ["usuario:administrar:todos"]))).Estado); // #204
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("DIR", ["catalogo:administrar:todos"]))).Estado);
        Assert.Equal(HttpStatusCode.Created, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("GES", ["predio:ver:todos"]))).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("POST", "/api/v1/roles", c, Cuerpo("GES", []))).Estado);
        var r = Elementos((await Get("/api/v1/roles", c)).Cuerpo).First(x => x.GetProperty("clave").GetString() == clave);
        Assert.Equal(("GES", false), (r.GetProperty("base").GetString(), r.GetProperty("sistema").GetBoolean()));
        // Una cuenta con el rol nuevo: actúa como GES, pero solo con sus permisos.
        var u = await CrearUsuario(Rol.Gestor);
        var ruta = $"/api/v1/usuarios/{u.Id}/rol";
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", ruta, c, new { rol = clave })).Estado);
        var (e, yo) = await Get("/api/v1/sesiones/actual", await Sesion(u.Id, true));
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.Equal("GES", yo.GetProperty("rol").GetString());
        Assert.Equal(["predio:ver:todos"], yo.GetProperty("permisos").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(1, (await Get($"/api/v1/usuarios?rol={clave}", c)).Cuerpo.GetProperty("total").GetInt64());
        // No se borra con cuentas ni si es de sistema.
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", $"/api/v1/roles/{clave}", c)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Pedir("DELETE", "/api/v1/roles/GES", c)).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("PUT", ruta, c, new { rol = "GES" })).Estado);
        Assert.Equal(HttpStatusCode.NoContent, (await Pedir("DELETE", $"/api/v1/roles/{clave}", c)).Estado);
        Assert.DoesNotContain(Elementos((await Get("/api/v1/roles", c)).Cuerpo), x => x.GetProperty("clave").GetString() == clave);
    }

    [Fact]
    public async Task Rf_Adm_02_VerificacionDeLaCadena()
    {
        var (yo, c) = await Adm();
        var ven = await Sesion((await CrearUsuario(Rol.Gestor)).Id, true);
        const string ruta = "/api/v1/bitacora/verificacion";
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(ruta, ven)).Estado);
        var (e, v) = await Get(ruta, c);
        Assert.Equal(HttpStatusCode.OK, e);
        Assert.True(v.GetProperty("integra").GetBoolean());
        Assert.True(v.GetProperty("total").GetInt64() > 0);
        // Alguien con acceso directo a la BD altera una fila (la del alta de este ADM: las demás pruebas
        // corren en paralelo) y la cadena lo delata. Se altera y restaura en SQL.
        await using var d = Dueno();
        await d.OpenAsync();
        var id = await d.ExecuteScalarAsync<long>(
            "SELECT bitacora_id FROM auditoria.bitacora WHERE entidad = 'seguridad.usuario' AND entidad_id = @u AND accion = 'INSERT'",
            new { u = yo.Id.ToString(CultureInfo.InvariantCulture) });
        async Task Alterar(string sql)
        {
            await using var tx = await d.BeginTransactionAsync();
            foreach (var q in new[] { "ALTER TABLE auditoria.bitacora DISABLE TRIGGER bitacora_append_only", sql, "ALTER TABLE auditoria.bitacora ENABLE TRIGGER bitacora_append_only" })
            {
                await d.ExecuteAsync(q, new { id }, tx);
            }
            await tx.CommitAsync();
        }
        await Alterar("UPDATE auditoria.bitacora SET entidad_id = entidad_id || '#' WHERE bitacora_id = @id");
        var (_, rota) = await Get(ruta, c);
        await Alterar("UPDATE auditoria.bitacora SET entidad_id = left(entidad_id, -1) WHERE bitacora_id = @id");
        Assert.False(rota.GetProperty("integra").GetBoolean());
        Assert.Equal(id, rota.GetProperty("primer_roto").GetInt64());
        Assert.True((await Get(ruta, c)).Cuerpo.GetProperty("integra").GetBoolean());
    }

    /// <summary>
    /// MIG-6 (#238): una rama (dos filas que siguen al mismo hash, cada una con su hash bien calculado) también rompe la
    /// cadena. Se inserta a mano como dueño de la base, se verifica en la misma transacción y se deshace.
    /// </summary>
    [Fact]
    public async Task Rf_Adm_02_UnaRamaRompeLaCadena()
    {
        var (yo, _) = await Adm();
        await using var d = Dueno();
        await d.OpenAsync();
        await using var tx = await d.BeginTransactionAsync();
        // El ALTER bloquea la tabla: mientras dure la transacción, las demás pruebas no escriben en la bitácora.
        await d.ExecuteAsync("SET LOCAL TimeZone = 'UTC'; ALTER TABLE auditoria.bitacora DISABLE TRIGGER bitacora_hash", transaction: tx);
        const string verificar = "SELECT total, rotos, primer_roto FROM auditoria.verificar_bitacora()";
        var (total0, rotos0, _) = await d.QuerySingleAsync<(long, long, long?)>(verificar, transaction: tx);
        var rama = await d.ExecuteScalarAsync<long>(
            """
            INSERT INTO auditoria.bitacora (usuario_id, accion, entidad, entidad_id, valor_anterior, valor_nuevo, fecha_hora, hash_anterior, hash)
            SELECT usuario_id, accion, entidad, entidad_id || '-rama', valor_anterior, valor_nuevo, fecha_hora, hash_anterior,
                   digest(coalesce(hash_anterior, ''::bytea) ||
                          convert_to(concat_ws('|', usuario_id, accion, entidad, entidad_id || '-rama',
                                               valor_anterior::text, valor_nuevo::text, fecha_hora::text), 'UTF8'), 'sha256')
              FROM auditoria.bitacora
             WHERE entidad = 'seguridad.usuario' AND entidad_id = @u AND accion = 'INSERT'
            RETURNING bitacora_id
            """,
            new { u = yo.Id.ToString(CultureInfo.InvariantCulture) },
            tx);
        var (total, rotos, primer) = await d.QuerySingleAsync<(long, long, long?)>(verificar, transaction: tx);
        await tx.RollbackAsync();
        // Solo la rama: su hash está bien calculado, pero repite el hash anterior de otra fila.
        Assert.Equal((total0 + 1, rotos0 + 1), (total, rotos));
        Assert.True(rotos0 > 0 || primer == rama, $"primer roto {primer}, rama {rama}");
    }

    /// <summary>Portada de roles.rs: cada rol del dominio existe y sus permisos parsean.</summary>
    [Fact]
    public async Task CadaRolDelDominioExisteYSusPermisosParsean()
    {
        await using var d = Dueno();
        foreach (var rol in Enum.GetValues<Rol>())
        {
            var permisos = (await d.QueryAsync<string>(
                "SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.rol r USING (rol_id) WHERE r.clave = @clave",
                new { clave = rol.Clave() })).ToList();
            Assert.NotEmpty(permisos);
            Assert.All(permisos, p => Permiso.Parse(p));
        }
    }

    /// <summary>RF-ROL-01: los permisos de cada rol de sistema son exactamente los de la matriz (ERS §14.1).</summary>
    [Theory]
    [InlineData("MOR", "documento:subir:propios pago:pagar:propios predio:ver:instrumento predio:ver:propios predio:vincular:propios tramite:solicitar:instrumento tramite:solicitar:propios")]
    [InlineData("GES", "cedula:editar:todos cobro:proponer:todos documento:revisar:todos documento:subir:todos identidad:validar:todos movimiento:abrir:exento ot:abrir:todos pago:conciliar:todos pago:proponer:todos pago:referencia:todos predio:trazar:ot predio:ver:todos recibo:pedir_cancelacion:todos tramite:solicitar:a_nombre tramite:ver:todos valor:proponer:todos")]
    [InlineData("DIR", "bitacora:leer:todos caso:reasignar:todos cedula:firmar:todos cobro:autorizar:todos controversia:resolver:todos estadistica:ver:todos movimiento:autorizar:alta movimiento:autorizar:exento movimiento:autorizar:todos pago:conciliar:todos pago:resolver:todos predio:ver:todos recibo:cancelar:todos tramite:ver:todos valor:autorizar:todos")]
    public async Task Rf_Rol_01_PermisosDeLaMatriz(string clave, string esperados)
    {
        await using var d = Dueno();
        var permisos = await d.QueryAsync<string>(
            "SELECT rp.permiso FROM seguridad.rol_permiso rp JOIN seguridad.rol r USING (rol_id) WHERE r.clave = @clave", new { clave });
        Assert.Equal(esperados.Split(' '), permisos.Order(StringComparer.Ordinal));
        Assert.Equal(0, await d.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.rol WHERE clave IN ('NOT', 'VEN', 'EDI', 'ANA', 'AUT', 'CAJ')"));
    }

    /// <summary>#815: lo que la API dice de cada permiso es justo lo que la base prohíbe, para cada base.</summary>
    [Fact]
    public async Task Rf_Rol_02_LaApiYLaBaseProhibenLoMismo()
    {
        var (_, c) = await Adm();
        await using var d = Dueno();
        var permisos = Elementos((await Get("/api/v1/permisos", c)).Cuerpo).ToList();
        Assert.NotEmpty(permisos);
        foreach (var p in permisos)
        {
            var prohibe = await d.QueryAsync<string>(
                "SELECT b FROM unnest(@bases) b WHERE seguridad.fn_permiso_prohibido(b::char(3), @permiso)",
                new { bases = Enum.GetValues<Rol>().Select(r => r.Clave()).ToArray(), permiso = p.GetProperty("permiso").GetString() });
            Assert.Equal(prohibe.Order(StringComparer.Ordinal), p.GetProperty("no_lo_reciben").EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>RF-ROL-02: la BD no deja darle a una base los permisos que su separación de funciones prohíbe.</summary>
    [Theory]
    [InlineData("ADM", "cedula:firmar:todos")]
    [InlineData("ADM", "movimiento:autorizar:alta")]
    [InlineData("GES", "pago:resolver:todos")]
    [InlineData("ADM", "recibo:cancelar:todos")]
    [InlineData("GES", "recibo:cancelar:todos")]
    [InlineData("GES", "movimiento:autorizar:alta")]
    [InlineData("GES", "cedula:firmar:todos")]
    [InlineData("GES", "caso:reasignar:todos")]
    [InlineData("ADM", "caso:reasignar:todos")]
    [InlineData("GES", "controversia:resolver:todos")]
    [InlineData("ADM", "controversia:resolver:todos")]
    [InlineData("DIR", "predio:trazar:ot")]
    [InlineData("DIR", "cedula:editar:todos")]
    [InlineData("GES", "pago:pagar:propios")] // #815
    [InlineData("DIR", "tramite:solicitar:instrumento")]
    [InlineData("ADM", "predio:ver:propios")]
    [InlineData("GES", "usuario:administrar:todos")] // #204: administrar solo el ADM
    [InlineData("GES", "catalogo:administrar:todos")]
    [InlineData("GES", "trabajo:administrar:todos")]
    [InlineData("DIR", "usuario:administrar:todos")]
    [InlineData("DIR", "catalogo:administrar:todos")]
    [InlineData("DIR", "trabajo:administrar:todos")]
    [InlineData("CIU", "bitacora:leer:todos")] // #863
    [InlineData("CIU", "predio:ver:todos")]
    [InlineData("CIU", "tramite:solicitar:a_nombre")]
    [InlineData("MOR", "cedula:firmar:todos")]
    [InlineData("MOR", "predio:trazar:ot")]
    public async Task Rf_Rol_02_LaBaseNoRecibePermisosProhibidos(string clave, string permiso)
    {
        await using var d = Dueno();
        await d.OpenAsync();
        await using var tx = await d.BeginTransactionAsync();
        await Assert.ThrowsAsync<PostgresException>(() => d.ExecuteAsync(
            "INSERT INTO seguridad.rol_permiso SELECT rol_id, @permiso FROM seguridad.rol WHERE clave = @clave", new { clave, permiso }, tx));
    }
}
