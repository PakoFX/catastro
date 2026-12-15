using System.Reflection;
using Catastro.Api;
using Catastro.Api.Auditoria;
using Catastro.Api.Dominio;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Api.Trabajos;
using Catastro.Core.Puertos;
using Dapper;
using Npgsql;

// Arranque de la API (equivale a crates/api/src/main.rs + app.rs).
Entorno.CargarDotEnv();
ConfiguracionDapper.Registrar();

// `catastro-api migrar`: aplica db/migrations con el DUEÑO de las tablas. La API nunca corre con ese usuario.
if (args is ["migrar", ..])
{
    var url = Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES")
        ?? throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES");
    var nuevas = await Migrador.Aplicar(Entorno.CadenaNpgsql(url), Migrador.Carpeta(), Console.Out);
    Console.WriteLine($"migraciones aplicadas ({nuevas} nuevas)");
    return;
}

// `catastro-api llave`: crea la llave Ed25519 de desarrollo y registra su clave pública (con el dueño).
// `catastro-api llave <correo> <kid>`: la llave de otro Director, en la carpeta de llaves (#235), para que firme y el worker emita con ella.
if (args is ["llave", var correoLlave, var kidLlave, ..])
{
    var carpeta = Llavero.DesdeEntorno().Carpeta ?? throw new InvalidOperationException("falta FIRMA_LLAVES_DIR o FIRMA_LLAVE_PRIVADA_PATH");
    await LlaveLocal.Registrar(
        Entorno.CadenaNpgsql(Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES") ?? throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES")),
        Llavero.Ruta(carpeta, kidLlave),
        kidLlave,
        correoLlave,
        Console.Out);
    return;
}

if (args is ["llave", ..])
{
    string Exigir(string n) => Environment.GetEnvironmentVariable(n) is { Length: > 0 } v ? v : throw new InvalidOperationException($"falta {n}");
    await LlaveLocal.Registrar(
        Entorno.CadenaNpgsql(Exigir("DATABASE_URL_MIGRACIONES")),
        LlaveLocal.Resolver(Exigir("FIRMA_LLAVE_PRIVADA_PATH")),
        Exigir("FIRMA_KID"),
        Environment.GetEnvironmentVariable("FIRMA_TITULAR") ?? "dir@demo.catastro.example",
        Console.Out);
    return;
}

// `catastro-api demo`: un usuario por rol. Solo con PERMITIR_DEMO=1 (local/test, o `make sembrar`).
if (args is ["demo", ..])
{
    if (Environment.GetEnvironmentVariable("PERMITIR_DEMO") != "1")
    {
        throw new InvalidOperationException("usa `make demo` (solo local/test) o define PERMITIR_DEMO=1");
    }
    await using var fuente = NpgsqlDataSource.Create(Entorno.CadenaNpgsql(
        Environment.GetEnvironmentVariable("DATABASE_URL") ?? throw new InvalidOperationException("falta DATABASE_URL")));
    await Catastro.Api.Dominio.Cuentas.Demo.Sembrar(fuente, Console.Out);
    return;
}

// `catastro-api pagar FOLIO`: confirma el SPEI o la tienda que pidió el ciudadano, sin Openpay. Solo local/test.
if (args is ["pagar", var folioPagar, ..])
{
    if (Environment.GetEnvironmentVariable("PERMITIR_DEMO") != "1")
    {
        throw new InvalidOperationException("usa `make pagar FOLIO=…` (solo local/test) o define PERMITIR_DEMO=1");
    }
    var configPagar = Configuracion.DesdeEntorno();
    await using var fuente = NpgsqlDataSource.Create(Entorno.CadenaNpgsql(configPagar.DatabaseUrl));
    await Catastro.Api.Dominio.Pagos.PagoSimulado.Confirmar(fuente, configPagar, folioPagar, Console.Out);
    return;
}

// `catastro-api vencer-plazo FOLIO`: termina el plazo de oposición de un cambio de propietario. Solo local/test.
if (args is ["vencer-plazo", var folioPlazo, ..])
{
    if (Environment.GetEnvironmentVariable("PERMITIR_DEMO") != "1")
    {
        throw new InvalidOperationException("usa `make vencer-plazo FOLIO=…` (solo local/test) o define PERMITIR_DEMO=1");
    }
    await using var fuente = NpgsqlDataSource.Create(Entorno.CadenaNpgsql(
        Environment.GetEnvironmentVariable("DATABASE_URL") ?? throw new InvalidOperationException("falta DATABASE_URL")));
    await Catastro.Api.Dominio.Ordenes.PlazoSimulado.Vencer(fuente, folioPlazo, Console.Out);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var config = Configuracion.DesdeEntorno();
builder.WebHost.UseUrls("http://" + config.Direccion.Replace("0.0.0.0", "+", StringComparison.Ordinal));

var s = builder.Services;
s.AddSingleton(config);
s.ConfigureHttpJsonOptions(o => Json.Configurar(o.SerializerOptions));
s.AddProblemDetails();
s.AddExceptionHandler<ManejadorErrores>();
// Fuera de Development, ASP.NET responde un 400 vacío ante un cuerpo inválido o un campo que falta.
// Con la excepción, ManejadorErrores lo convierte en el 422 problem+json del contrato.
s.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
s.AddOpenApi("v1", o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info = new()
    {
        Title = "API del Catastro Municipal de Coatzacoalcos",
        Version = Entorno.Version,
        Description = "Prototipo académico con datos ficticios. Errores en `application/problem+json` (RFC 9457).",
    };
    return Task.CompletedTask;
}));
s.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins([.. config.OrigenesCors])
    .AllowCredentials()
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
    .WithHeaders("content-type", SolicitudId.Encabezado, "idempotency-key")
    .WithExposedHeaders(SolicitudId.Encabezado)));
s.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = 16 * 1024 * 1024);
s.AddRequestTimeouts(o => o.DefaultPolicy = new() { Timeout = TimeSpan.FromSeconds(30), TimeoutStatusCode = 408 });

s.AgregarLimitePorIp();

// Base de datos: catastro_app (RLS aplica) y catastro_publico (solo el verificador).
s.AddSingleton(_ => NpgsqlDataSource.Create(Entorno.CadenaNpgsql(config.DatabaseUrl)));
s.AddKeyedSingleton("publico", (_, _) => NpgsqlDataSource.Create(Entorno.CadenaNpgsql(config.DatabaseUrlPublico)));
s.AddSingleton<Pg>();
s.AddSingleton<PgSistema>();
s.AddSingleton<Catastro.Api.Dominio.Predios.CacheTeselas>();

// Puertos del sistema.
s.AddSingleton<IReloj, RelojSistema>();
s.AddSingleton<IAleatorio, AleatorioSo>();
// Correo: Resend si hay RESEND_API_KEY; si no, el doble que solo registra el asunto.
if (config.ResendApiKey is { } llaveResend)
{
    s.AddSingleton<ICorreos>(sp => new Resend(
        Resend.Cliente(), llaveResend, config.CorreoRemitente, sp.GetRequiredService<ILogger<Resend>>()));
}
else
{
    s.AddSingleton<ICorreos, CorreoFalso>();
}
// CURP contra RENAPO (RF-CTA-05): Didit si hay DIDIT_API_KEY; si no, el doble con sus CURP de prueba.
if (config.DiditApiKey is { } llaveDidit)
{
    s.AddSingleton<IValidadorCurp>(_ => new RenapoDidit(RenapoDidit.Cliente(), llaveDidit));
}
else
{
    s.AddSingleton<IValidadorCurp, RenapoFalso>();
}

// Auditoría: el sujeto y sus observadores.
s.AddSingleton<ObservadorBd>();
s.AddHostedService(sp => sp.GetRequiredService<ObservadorBd>());
s.AddSingleton<IObservador>(sp => sp.GetRequiredService<ObservadorBd>());
s.AddSingleton<IObservador, ObservadorLog>();
s.AddSingleton<Auditor>();

// Worker de la cola (outbox) en el mismo proceso. WORKER=0 lo apaga (pruebas, o si corre el de Rust).
s.AddSingleton<IManejadorTrabajo, ManejadorCorreo>();
s.AddSingleton<IManejadorTrabajo, ManejadorLimpiarArchivo>();
s.AddSingleton<IManejadorTrabajo, Catastro.Api.Dominio.Cuentas.ManejadorConsultarCurp>();
if (Environment.GetEnvironmentVariable("WORKER") != "0")
{
    s.AddHostedService<Worker>();
}

var modulos = Modulos.Descubrir();
foreach (var m in modulos)
{
    Modulos.Registrar(m, s);
}

var app = builder.Build();
// Resuelve la pasarela al arrancar: el log dice desde el inicio cuál usa (real, falsa o mal configurada).
app.Services.GetService<Catastro.Core.Pagos.IPasarelaPago>();
// Y avisa de lo que haría que un pago «no termine» en silencio: llave de firma, webhook y worker.
AvisosArranque.Revisar(Environment.GetEnvironmentVariable, File.Exists, config,
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AvisosArranque)));
app.UseForwardedHeaders();
app.UseExceptionHandler();
// #654: las respuestas de error sin cuerpo (una ruta que no existe o un id que no cumple `{id:long}`) salen como problem+json.
// #873: el 404 sale con el mismo `type` que los de la API (no-encontrado), no con el genérico de ASP.NET.
app.UseStatusCodePages(async c =>
{
    if (c.HttpContext.Response.StatusCode == StatusCodes.Status404NotFound)
    {
        await Problemas.Escribir(c.HttpContext, Problemas.De(new Catastro.Core.NoEncontrado("ruta")));
        return;
    }
    // Los demás (405, 415…) como antes: el ProblemDetails de ASP.NET.
    await c.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>()
        .WriteAsync(new() { HttpContext = c.HttpContext, ProblemDetails = { Status = c.HttpContext.Response.StatusCode } });
});
app.UsarSolicitudId();
// #872: una escritura que llega desde otro sitio (Origin ajeno) es 403 antes de tocar nada.
app.UsarOrigenEscrituras(config);
// #691: un NUL en la consulta (?q=%00) es 422 antes de llegar a la base; en el cuerpo lo rechaza TextoSinNul.
app.Use(async (http, siguiente) =>
{
    if (http.Request.Query.FirstOrDefault(q => q.Value.Any(v => v?.Contains('\0', StringComparison.Ordinal) == true)) is { Key: { } campo })
    {
        await Problemas.Escribir(http, Problemas.De(new Catastro.Core.Validacion(campo, Problemas.CaracteresNoValidos)));
        return;
    }
    await siguiente(http);
});
app.UseCors();
app.UseRouting();
app.UseRequestTimeouts();
app.UsarAuditoria();
app.UseRateLimiter();

app.MapOpenApi("/api/v1/openapi.json");
app.UseSwaggerUI(o =>
{
    o.RoutePrefix = "api/v1/docs";
    o.SwaggerEndpoint("/api/v1/openapi.json", "Catastro");
});

var api = app.MapGroup("/api/v1");
foreach (var m in modulos)
{
    Modulos.Mapear(m, api);
}

await app.RunAsync();

/// <summary>Punto de entrada; público para las pruebas con WebApplicationFactory.</summary>
public partial class Program;

/// <summary>Descubre y monta los módulos de <c>Dominio/</c> (toda clase que implemente <see cref="IModulo"/>).</summary>
internal static class Modulos
{
    public static Type[] Descubrir() =>
    [
        .. typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IModulo)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal),
    ];

    public static void Registrar(Type modulo, IServiceCollection s) => Llamar(nameof(RegistrarDe), modulo, s);

    public static void Mapear(Type modulo, RouteGroupBuilder api) => Llamar(nameof(MapearDe), modulo, api);

    private static void RegistrarDe<T>(IServiceCollection s) where T : IModulo => T.Registrar(s);

    private static void MapearDe<T>(RouteGroupBuilder api) where T : IModulo => T.Mapear(api);

    private static void Llamar(string metodo, Type modulo, object arg) =>
        typeof(Modulos).GetMethod(metodo, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(modulo)
            .Invoke(null, [arg]);
}

/// <summary>Variables de entorno: <c>.env</c> de la raíz del repo (como dotenvy) y URLs de Postgres.</summary>
internal static class Entorno
{
    public static string Version { get; } =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    /// <summary>Carpeta del <c>.env</c> que se cargó (la raíz del repo en local); <c>null</c> si no hubo.</summary>
    public static string? Raiz { get; private set; }

    /// <summary>Carga el primer <c>.env</c> que encuentre subiendo desde el directorio actual. No pisa lo ya definido.</summary>
    public static void CargarDotEnv()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(ruta))
            {
                continue;
            }
            Raiz = dir.FullName;
            foreach (var linea in File.ReadAllLines(ruta))
            {
                var l = linea.Trim();
                var i = l.IndexOf('=', StringComparison.Ordinal);
                if (l.StartsWith('#') || i <= 0)
                {
                    continue;
                }
                var (k, v) = (l[..i].Trim(), l[(i + 1)..].Trim().Trim('"'));
                if (Environment.GetEnvironmentVariable(k) is null)
                {
                    Environment.SetEnvironmentVariable(k, v);
                }
            }
            return;
        }
    }

    /// <summary><c>postgres://usuario:clave@host:puerto/base</c> → cadena de conexión de Npgsql.</summary>
    public static string CadenaNpgsql(string url)
    {
        if (!url.StartsWith("postgres", StringComparison.Ordinal))
        {
            return url;
        }
        var u = new Uri(url);
        var credenciales = u.UserInfo.Split(':', 2).Select(Uri.UnescapeDataString).ToArray();
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = u.Host,
            Port = u.Port > 0 ? u.Port : 5432,
            Database = u.AbsolutePath.TrimStart('/'),
            Username = credenciales[0],
            Password = credenciales.Length > 1 ? credenciales[1] : null,
            MaxPoolSize = 20,
            Timeout = 5,
        };
        return b.ConnectionString;
    }
}
