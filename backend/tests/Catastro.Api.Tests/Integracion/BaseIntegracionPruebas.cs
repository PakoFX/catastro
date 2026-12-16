using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Catastro.Api.Auditoria;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Tests.Integracion;

/// <summary>
/// La API completa en memoria contra el PostGIS de pruebas (<c>make up AMBIENTE=test</c> + migrar).
/// Toma las variables de <c>.env.test</c>. Solo pruebas unitarias: <c>dotnet test --filter Category!=Integracion</c>.
/// </summary>
public sealed class ApiDePrueba : WebApplicationFactory<Program>
{
    public ApiDePrueba()
    {
        CargarEnvTest();
        Environment.SetEnvironmentVariable("WORKER", "0"); // el worker se corre a mano en las pruebas
        Environment.SetEnvironmentVariable("ARCHIVOS", "memoria"); // nada sube al bucket de R2
        Environment.SetEnvironmentVariable("PASARELA", "falsa"); // nunca se llama al sandbox de Openpay
        Environment.SetEnvironmentVariable("SIN_SEGUNDO_FACTOR", "0"); // aunque el .env local lo apague, las pruebas exigen el TOTP
        Environment.SetEnvironmentVariable("OPENPAY_WEBHOOK_USER", "openpay");
        Environment.SetEnvironmentVariable("OPENPAY_WEBHOOK_PASSWORD", "secreto-de-prueba");
        // #235: las llaves de los Directores de prueba (Escenario.LlaveDe) van aquí, como en el servidor.
        Environment.SetEnvironmentVariable("FIRMA_LLAVES_DIR", CarpetaLlaves);
    }

    /// <summary>Carpeta de llaves de firma de la API de prueba (una por kid, nunca en el repo).</summary>
    public static string CarpetaLlaves { get; } = Path.Combine(Path.GetTempPath(), "catastro-llaves-prueba");

    /// <summary>
    /// Las pruebas corren como producción: ASP.NET se porta distinto en Development (por ejemplo,
    /// solo ahí lanza excepción ante un cuerpo inválido), y eso escondía un 400 vacío en lugar del 422.
    /// </summary>
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
        Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseEnvironment(builder, "Production");

    public NpgsqlDataSource Fuente => Services.GetRequiredService<NpgsqlDataSource>();

    public Pg Pg => Services.GetRequiredService<Pg>();

    private static void CargarEnvTest()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, ".env.test");
            if (!File.Exists(ruta))
            {
                continue;
            }
            foreach (var l in File.ReadAllLines(ruta).Select(x => x.Trim()))
            {
                var i = l.IndexOf('=', StringComparison.Ordinal);
                if (!l.StartsWith('#') && i > 0 && Environment.GetEnvironmentVariable(l[..i].Trim()) is null)
                {
                    Environment.SetEnvironmentVariable(l[..i].Trim(), l[(i + 1)..].Trim().Trim('"'));
                }
            }
            return;
        }
    }
}

[Trait("Category", "Integracion")]
public sealed class BaseIntegracionPruebas(ApiDePrueba api, Xunit.Abstractions.ITestOutputHelper salida) : IClassFixture<ApiDePrueba>
{
    [Fact]
    public async Task SaludListaConsultaPostgis()
    {
        using var http = api.CreateClient();
        var r = await http.GetAsync(new Uri("/api/v1/salud/lista", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal("lista", json.RootElement.GetProperty("estado").GetString());
        Assert.StartsWith("3.5", json.RootElement.GetProperty("postgis").GetString(), StringComparison.Ordinal);
        Assert.True(r.Headers.Contains("x-request-id"));
    }

    [Fact]
    public async Task SinCookieOSesionInexistenteEsNoAutenticado()
    {
        var http = new DefaultHttpContext { RequestServices = api.Services };
        await Assert.ThrowsAsync<NoAutenticado>(async () => await Sesion.BindAsync(http));
        http.Request.Headers.Cookie = $"{Sesion.Cookie}={Guid.CreateVersion7()}";
        await Assert.ThrowsAsync<NoAutenticado>(async () => await Sesion.BindAsync(http));
    }

    [Fact]
    public async Task UnaSesionVigenteArmaElActorConSusPermisos()
    {
        var usuario = await Escenario.Usuario(Rol.Ciudadano);
        Guid sesionId;
        await using (var tx = await api.Pg.Iniciar(new Contexto(null, Guid.CreateVersion7())))
        {
            sesionId = await tx.CrearSesion(usuario, DateTimeOffset.UtcNow.AddHours(8));
            await tx.Confirmar();
        }
        var http = new DefaultHttpContext { RequestServices = api.Services };
        http.Request.Headers.Cookie = $"otra=1; {Sesion.Cookie}={sesionId}";

        var s = await Sesion.BindAsync(http);

        Assert.NotNull(s);
        Assert.Equal((usuario, Rol.Ciudadano), (s.Actor.UsuarioId, s.Actor.Rol));
        Assert.NotEmpty(s.Permisos);
        Assert.False(s.SegundoFactor);
        Assert.Throws<Prohibido>(() => s.ExigirPersonal());

        await using (var tx = await api.Pg.Iniciar(s.Ctx))
        {
            await tx.RevocarSesion(sesionId);
            await tx.Confirmar();
        }
        await Assert.ThrowsAsync<NoAutenticado>(async () => await Sesion.BindAsync(http));
    }

    [Fact]
    public async Task LaTransaccionFijaElContextoDeRls()
    {
        var ctx = new Contexto(new Actor(new UsuarioId(42), new PersonaId(7), Rol.Director), Guid.CreateVersion7());
        await using var tx = await api.Pg.Iniciar(ctx);
        var (u, r, q) = await tx.Conexion.QuerySingleAsync<(string, string, string)>(tx.Cmd(
            "SELECT current_setting('app.usuario_id'), current_setting('app.rol'), current_setting('app.request_id')"));
        Assert.Equal(("42", "DIR", ctx.RequestId.ToString()), (u, r, q));
    }

    [Fact]
    public async Task LaCuentaDeLaApiNoEsDuenaDeLasTablas()
    {
        // Si catastro_app fuera dueño, RLS no le aplicaría.
        await using var c = await api.Fuente.OpenConnectionAsync();
        var (usuario, dueno) = await c.QuerySingleAsync<(string, string)>(
            "SELECT current_user::text, tableowner::text FROM pg_tables WHERE schemaname = 'cartografia' AND tablename = 'predio'");
        Assert.Equal("catastro_app", usuario);
        Assert.NotEqual(usuario, dueno);
    }

    [Fact]
    public async Task RollbackSiNoSeConfirma()
    {
        var ctx = Contexto.Sistema();
        var marca = $"rollback-{Guid.CreateVersion7()}";
        await using (var tx = await api.Pg.Iniciar(ctx))
        {
            await tx.Encolar(new ConsultarCargo(marca));
            // sin Confirmar: al desecharse hace ROLLBACK
        }
        Assert.Equal(0, await Contar(marca));
    }

    [Fact]
    public async Task ElWorkerEjecutaLoEncoladoYLoMarcaTerminado()
    {
        var correos = new CorreosEnMemoria();
        var worker = new Worker(api.Fuente, [new ManejadorCorreo(correos)], NullLogger<Worker>.Instance);

        var asunto = $"prueba {Guid.CreateVersion7()}";
        await using (var tx = await api.Services.GetRequiredService<PgSistema>().Iniciar(Contexto.Sistema()))
        {
            await tx.Encolar(new EnviarCorreo(Correo.Nuevo("ana@correo.mx"), asunto, "<p>hola</p>", "hola"));
            await tx.Confirmar();
        }

        // Otras clases de prueba corren en paralelo y también encolan correos: se procesa hasta dar con el nuestro.
        // Con 200 a veces no alcanzaba (la cola crece con cada prueba que manda correos); la cola se vacía antes de 2000.
        for (var i = 0; i < 2000 && !correos.Enviados.Any(m => m.Asunto == asunto); i++)
        {
            Assert.True(await worker.UnaVez(CancellationToken.None), "la cola se vació sin tomar el trabajo");
        }
        Assert.Contains(correos.Enviados, m => m.Asunto == asunto);
        await using var c = await api.Fuente.OpenConnectionAsync();
        var terminado = await c.ExecuteScalarAsync<bool>(
            "SELECT terminado_en IS NOT NULL FROM auditoria.cola_trabajo WHERE payload->>'asunto' = @asunto", new { asunto });
        Assert.True(terminado);
    }

    [Fact]
    public async Task SiResendTardaElTrabajoSeReintentaYElWorkerNoSeCae()
    {
        // HttpClient avisa su tiempo de espera con TaskCanceledException; antes escapaba del worker y apagaba la API.
        var asunto = $"lento {Guid.CreateVersion7()}";
        var worker = new Worker(api.Fuente, [new ManejadorCorreo(new CorreoLento(asunto))], NullLogger<Worker>.Instance);
        await using (var tx = await api.Services.GetRequiredService<PgSistema>().Iniciar(Contexto.Sistema()))
        {
            await tx.Encolar(new EnviarCorreo(Correo.Nuevo("ana@correo.mx"), asunto, "<p>hola</p>", "hola"));
            await tx.Confirmar();
        }

        await using var c = await api.Fuente.OpenConnectionAsync();
        const string Error = "SELECT ultimo_error FROM auditoria.cola_trabajo WHERE payload->>'asunto' = @asunto AND terminado_en IS NULL";
        for (var i = 0; i < 200 && await c.ExecuteScalarAsync<string?>(Error, new { asunto }) is null; i++)
        {
            Assert.True(await worker.UnaVez(CancellationToken.None), "la cola se vació sin tomar el trabajo");
        }
        Assert.NotNull(await c.ExecuteScalarAsync<string?>(Error, new { asunto }));
    }

    [Fact]
    public async Task ElRegistroDeSolicitudesLlegaALaBd()
    {
        var auditor = api.Services.GetRequiredService<Auditor>();
        var id = Guid.CreateVersion7();
        auditor.Notificar(new EventoSolicitud(Guid.CreateVersion7(), id, null, null, "GET", "/api/v1/prueba/{id}", 200, 1,
            IPAddress.Loopback, "pruebas", DateTimeOffset.UtcNow));
        await using var c = await api.Fuente.OpenConnectionAsync();
        for (var i = 0; i < 50; i++)
        {
            if (await c.ExecuteScalarAsync<long>(
                    "SELECT count(*) FROM auditoria.registro_solicitud WHERE request_id = @id", new { id }) == 1)
            {
                return;
            }
            await Task.Delay(100);
        }
        Assert.Fail("el ObservadorBd no guardó el evento");
    }

    [Fact]
    public async Task ElPersonalDelEscenarioTraeSegundoFactor()
    {
        var usuario = await Escenario.Usuario(Rol.Director);
        var http = new DefaultHttpContext { RequestServices = api.Services };
        http.Request.Headers.Cookie = $"{Sesion.Cookie}={await Escenario.Sesion(usuario, Rol.Director)}";
        var s = await Sesion.BindAsync(http);
        Assert.Equal(Rol.Director, s!.Actor.Rol);
        Assert.Equal(usuario, s.ExigirPersonal().UsuarioId);
    }

    /// <summary>
    /// El contrato no cambia: cada operación que publica C# existe en el de Rust (docs/api/openapi.json)
    /// con el mismo operationId, los mismos códigos de respuesta y los mismos campos de entrada y salida.
    /// Imprime el avance de la migración.
    /// </summary>
    [Fact]
    public async Task CadaOperacionCoincideConElContrato()
    {
        using var http = api.CreateClient();
        using var csharp = JsonDocument.Parse(await http.GetStringAsync(new Uri("/api/v1/openapi.json", UriKind.Relative)));
        var rutaContrato = Path.Combine(Migrador.Carpeta(), "..", "..", "docs", "api", "openapi.json");
        using var rust = JsonDocument.Parse(await File.ReadAllTextAsync(rutaContrato));
        var (cs, ru) = (csharp.RootElement, rust.RootElement);

        var errores = new List<string>();
        var total = ru.GetProperty("paths").EnumerateObject().Sum(p => p.Value.EnumerateObject().Count());
        var migradas = 0;
        foreach (var ruta in cs.GetProperty("paths").EnumerateObject())
        {
            foreach (var op in ruta.Value.EnumerateObject())
            {
                var nombre = $"{op.Name.ToUpperInvariant()} {ruta.Name}";
                if (!ru.GetProperty("paths").TryGetProperty(ruta.Name, out var rr) || !rr.TryGetProperty(op.Name, out var o))
                {
                    errores.Add($"{nombre}: no existe en el contrato de Rust");
                    continue;
                }
                migradas++;
                var c = op.Value;
                if (Texto(c, "operationId") != Texto(o, "operationId"))
                {
                    errores.Add($"{nombre}: operationId {Texto(c, "operationId")} en vez de {Texto(o, "operationId")}");
                }
                var codigosRust = o.GetProperty("responses").EnumerateObject().Select(x => x.Name).Order().ToList();
                var codigosCs = c.GetProperty("responses").EnumerateObject().Select(x => x.Name).ToHashSet();
                foreach (var falta in codigosRust.Where(x => !codigosCs.Contains(x)))
                {
                    errores.Add($"{nombre}: falta la respuesta {falta}");
                }
                Comparar(nombre + " (cuerpo)", Esquema(ru, Cuerpo(o)), Esquema(cs, Cuerpo(c)), errores);
                foreach (var r in o.GetProperty("responses").EnumerateObject())
                {
                    if (c.GetProperty("responses").TryGetProperty(r.Name, out var rc))
                    {
                        Comparar($"{nombre} ({r.Name})", Esquema(ru, Json(r.Value)), Esquema(cs, Json(rc)), errores);
                    }
                }
            }
        }
        salida.WriteLine($"Migración: {migradas} de {total} operaciones del contrato");
        Assert.True(errores.Count == 0, string.Join(Environment.NewLine, errores));
    }

    private static string? Texto(JsonElement e, string p) => e.TryGetProperty(p, out var v) ? v.GetString() : null;

    private static JsonElement? Cuerpo(JsonElement op) =>
        op.TryGetProperty("requestBody", out var b) ? Json(b) : null;

    /// <summary>Esquema de <c>content.application/json.schema</c>, si lo hay.</summary>
    private static JsonElement? Json(JsonElement e) =>
        e.TryGetProperty("content", out var c) && c.TryGetProperty("application/json", out var j) && j.TryGetProperty("schema", out var s)
            ? s : null;

    /// <summary>Nombres de las propiedades del esquema (sigue <c>$ref</c> y arreglos).</summary>
    private static string[]? Esquema(JsonElement doc, JsonElement? s)
    {
        if (s is not { } e)
        {
            return null;
        }
        if (e.TryGetProperty("items", out var items))
        {
            return Esquema(doc, items);
        }
        if (e.TryGetProperty("$ref", out var r))
        {
            e = doc.GetProperty("components").GetProperty("schemas").GetProperty(r.GetString()!.Split('/')[^1]);
        }
        // `serde(flatten)` en Rust sale como allOf: se juntan las propiedades de todas las partes.
        var propias = e.TryGetProperty("properties", out var p) ? p.EnumerateObject().Select(x => x.Name) : [];
        var heredadas = e.TryGetProperty("allOf", out var todas)
            ? todas.EnumerateArray().SelectMany(x => Esquema(doc, x) ?? [])
            : [];
        return [.. propias.Concat(heredadas).Distinct().Order(StringComparer.Ordinal)];
    }

    private static void Comparar(string donde, string[]? rust, string[]? csharp, List<string> errores)
    {
        if (rust is null)
        {
            return;
        }
        if (csharp is null || !rust.SequenceEqual(csharp))
        {
            errores.Add($"{donde}: campos [{string.Join(", ", csharp ?? [])}] en vez de [{string.Join(", ", rust)}]");
        }
    }

    /// <summary>
    /// El registro de solicitudes guarda el código REAL de la respuesta también cuando la solicitud termina en
    /// excepción (401, 422…). Antes quedaba 200: el manejador de errores va afuera del middleware.
    /// </summary>
    [Fact]
    public async Task ElRegistroDeSolicitudesGuardaElCodigoRealDeLosErrores()
    {
        using var http = api.CreateClient();
        var casos = new (Func<Task<HttpResponseMessage>> Pedir, int Esperado)[]
        {
            (() => http.GetAsync(new Uri("/api/v1/sesiones/actual", UriKind.Relative)), 401),
            (() => http.PostAsJsonAsync(new Uri("/api/v1/cuentas", UriKind.Relative), new { nombre = "x" }), 422),
        };
        foreach (var (pedir, esperado) in casos)
        {
            var id = Guid.CreateVersion7();
            http.DefaultRequestHeaders.Remove("x-request-id");
            http.DefaultRequestHeaders.Add("x-request-id", id.ToString());
            Assert.Equal(esperado, (int)(await pedir()).StatusCode);
            await using var c = await api.Fuente.OpenConnectionAsync();
            short? guardado = null;
            for (var i = 0; i < 50 && guardado is null; i++)
            {
                guardado = await c.ExecuteScalarAsync<short?>(
                    "SELECT estado FROM auditoria.registro_solicitud WHERE request_id = @id", new { id });
                if (guardado is null)
                {
                    await Task.Delay(100);
                }
            }
            Assert.Equal((short)esperado, guardado);
        }
    }

    /// <summary>Un cuerpo al que le faltan campos obligatorios: 422 con cada campo que falta (los opcionales no).</summary>
    [Fact]
    public async Task ElCampoObligatorioQueFaltaVaEnCampos()
    {
        using var http = api.CreateClient();
        var r = await http.PostAsJsonAsync(new Uri("/api/v1/cuentas", UriKind.Relative), new { nombre = "Ana", segundo_apellido = (string?)null });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var campos = JsonElement.Parse(await r.Content.ReadAsStringAsync()).GetProperty("campos");
        foreach (var c in new[] { "correo", "celular", "contrasena" })
        {
            Assert.Equal("Este dato es obligatorio", campos.GetProperty(c).GetString());
        }
        Assert.False(campos.TryGetProperty("rfc", out _)); // opcional (string?)
        Assert.False(campos.TryGetProperty("cuerpo", out _));
    }

    /// <summary>Apellido y CURP dependen del tipo de persona (la moral no los lleva): los exige la validación, no el contrato.</summary>
    [Fact]
    public async Task LaPersonaFisicaSinApellidoNiCurpVaEnCampos()
    {
        using var http = api.CreateClient();
        var r = await http.PostAsJsonAsync(new Uri("/api/v1/cuentas", UriKind.Relative), new
        {
            nombre = "Ana",
            correo = "ana.sin.curp@ejemplo.com",
            celular = "9211234567",
            contrasena = "una-contrasena-larga-2026",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var campos = JsonElement.Parse(await r.Content.ReadAsStringAsync()).GetProperty("campos");
        Assert.True(campos.TryGetProperty("primer_apellido", out _));
        Assert.True(campos.TryGetProperty("curp", out _));
    }

    /// <summary>Portada de rls.rs (fase 2): un ciudadano NO ve predios ajenos, ventanilla sí y sin actor nada.</summary>
    [Fact]
    public async Task CiudadanoSoloVeLoSuyoYVentanillaTodo()
    {
        var ciudadano = await Escenario.Usuario(Rol.Ciudadano);
        var ventanilla = await Escenario.Usuario(Rol.Gestor);
        var persona = await Escenario.PersonaDe(ciudadano);
        var (propio, _) = await Escenario.Predio(persona);
        var (ajeno, _) = await Escenario.Predio(null);
        async Task<long[]> Visibles(Actor? actor)
        {
            await using var tx = await api.Pg.Iniciar(new Contexto(actor, Guid.CreateVersion7()));
            return [.. await tx.Conexion.QueryAsync<long>(tx.Cmd(
                "SELECT predio_id FROM cartografia.predio WHERE predio_id IN (@propio, @ajeno) ORDER BY 1", new { propio, ajeno }))];
        }
        Assert.Equal([propio], await Visibles(new Actor(ciudadano, persona, Rol.Ciudadano)));
        Assert.Equal([propio, ajeno], await Visibles(new Actor(ventanilla, await Escenario.PersonaDe(ventanilla), Rol.Gestor)));
        Assert.Empty(await Visibles(null)); // sin actor no se ve nada
    }

    private async Task<long> Contar(string openpayId)
    {
        await using var c = await api.Fuente.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM auditoria.cola_trabajo WHERE payload->>'openpay_id' = @openpayId", new { openpayId });
    }

    /// <summary>Como Resend cuando no responde a tiempo: solo para el asunto indicado.</summary>
    private sealed class CorreoLento(string asunto) : ICorreos
    {
        public Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default) =>
            mensaje.Asunto == asunto
                ? throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 5 seconds elapsing.")
                : Task.CompletedTask;
    }

    private sealed class CorreosEnMemoria : ICorreos
    {
        public List<EnviarCorreo> Enviados { get; } = [];

        public Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default)
        {
            Enviados.Add(mensaje);
            return Task.CompletedTask;
        }
    }
}
