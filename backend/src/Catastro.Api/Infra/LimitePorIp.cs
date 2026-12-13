using System.Net;
using System.Threading.RateLimiting;
using Catastro.Core;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace Catastro.Api.Infra;

/// <summary>
/// #767: cuántas veces por IP se puede registrar una cuenta, iniciar sesión o (#644) consultar el verificador. Los topes son holgados porque una escuela o
/// una oficina completa sale a internet con la misma IP. Al pasarse, 429 con <c>problem+json</c>.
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

    /// <summary>#644: consultas al verificador público por IP cada minuto (cada una escribe en la bitácora de verificaciones).</summary>
    public const int MaxVerificaciones = 60;

    // De dónde puede llegar Caddy (el proxy): la propia máquina o la red de Docker.
    private static readonly string[] RedesDelProxy = ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7"];

    public static IServiceCollection AgregarLimitePorIp(this IServiceCollection servicios)
    {
        // Detrás de Caddy todas las peticiones llegan con la IP del proxy: la de la persona viene en X-Forwarded-For. Solo se
        // le cree al proxy, y Caddy la sobrescribe: nadie se la inventa desde afuera.
        servicios.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Clear();
            foreach (var red in RedesDelProxy)
            {
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(red));
            }
        });
        return servicios.AddRateLimiter(o =>
        {
            o.AddPolicy(Registro, http => Por(http, MaxRegistros, TimeSpan.FromMinutes(MinutosRegistro)));
            o.AddPolicy(Ingreso, http => Por(http, MaxIngresos, TimeSpan.FromMinutes(1)));
            o.AddPolicy(Verificador, http => Por(http, MaxVerificaciones, TimeSpan.FromMinutes(1)));
            o.OnRejected = async (c, _) => await Problemas.Escribir(
                c.HttpContext, Problemas.De(new DemasiadosIntentos("Hay demasiados intentos desde tu conexión; espera unos minutos e inténtalo de nuevo")));
        });
    }

    private static RateLimitPartition<string> Por(HttpContext http, int maximo, TimeSpan ventana) =>
        http.Connection.RemoteIpAddress is { } ip
            ? RateLimitPartition.GetFixedWindowLimiter(
                ip.ToString(), _ => new FixedWindowRateLimiterOptions { PermitLimit = maximo, Window = ventana })
            : RateLimitPartition.GetNoLimiter("");
}
