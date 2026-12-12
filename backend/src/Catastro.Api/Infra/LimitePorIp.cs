using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Catastro.Api.Auditoria;
using Catastro.Core;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace Catastro.Api.Infra;

/// <summary>
/// Límites de registro, ingreso y verificación pública. Una escuela u oficina puede compartir una IP.
/// </summary>
public static class LimitePorIp
{
    public const string Registro = "registro";
    public const string Ingreso = "ingreso";
    public const string Verificador = "verificador";

    /// <summary>Cuentas nuevas por IP cada <see cref="MinutosRegistro"/> minutos.</summary>
    public const int MaxRegistros = 30;
    public const int MinutosRegistro = 10;

    /// <summary>Inicios de sesión por IP cada minuto.</summary>
    public const int MaxIngresos = 60;

    /// <summary>Consultas al verificador por IP cada minuto.</summary>
    public const int MaxVerificaciones = 60;

    public static IServiceCollection AgregarLimitePorIp(this IServiceCollection servicios)
    {
        // Caddy tiene una IP fija en Compose y genera X-Forwarded-For. En local la conexión es directa.
        servicios.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((o, config) =>
        {
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            o.ForwardedHeaders = ForwardedHeaders.None;
            if (config["CADDY_PROXY_IP"] is { Length: > 0 } direccion)
            {
                o.KnownProxies.Add(IPAddress.Parse(direccion));
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
                o.ForwardLimit = 1;
            }
        });
        return servicios.AddRateLimiter(o =>
        {
            o.AddPolicy(Registro, http => Por(http, MaxRegistros, TimeSpan.FromMinutes(MinutosRegistro)));
            o.AddPolicy(Ingreso, http => Por(http, MaxIngresos, TimeSpan.FromMinutes(1)));
            o.AddPolicy(Verificador, http =>
            {
                var ip = http.Connection.RemoteIpAddress;
                if (ip?.IsIPv4MappedToIPv6 == true)
                {
                    ip = ip.MapToIPv4();
                }
                return VentanaFija(ip?.ToString() ?? "", MaxVerificaciones, TimeSpan.FromMinutes(1));
            });
            o.OnRejected = async (c, _) =>
            {
                var http = c.HttpContext;
                if (http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == Verificador)
                {
                    http.Items[MiddlewareAuditoria.RechazoLimiteVerificador] = true;
                    if (c.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera))
                    {
                        http.Response.Headers.RetryAfter = Math.Ceiling(espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                    }
                }
                await Problemas.Escribir(http, Problemas.De(new DemasiadosIntentos(
                    "Hay demasiados intentos desde tu conexión; espera unos minutos e inténtalo de nuevo")));
            };
        });
    }

    private static RateLimitPartition<string> Por(HttpContext http, int maximo, TimeSpan ventana) =>
        http.Connection.RemoteIpAddress is { } ip
            ? VentanaFija(ip.ToString(), maximo, ventana)
            : RateLimitPartition.GetNoLimiter("");

    private static RateLimitPartition<string> VentanaFija(string clave, int maximo, TimeSpan ventana) =>
        RateLimitPartition.GetFixedWindowLimiter(clave, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = maximo,
            Window = ventana,
            QueueLimit = 0,
        });
}
