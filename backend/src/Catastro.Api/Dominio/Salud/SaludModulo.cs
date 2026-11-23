using System.Reflection;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;

namespace Catastro.Api.Dominio.Salud;

/// <summary>
/// Health checks. Ninguno consulta servicios externos: una caída de Openpay no debe reiniciar el contenedor.
/// </summary>
public sealed class SaludModulo : IModulo
{
    public sealed record Vivo(string Estado, string Version);

    public sealed record Lista(string Estado, string Postgis);

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/salud").WithTags("salud");

        g.MapGet("", () => TypedResults.Ok(new Vivo("vivo", Version)))
            .WithName("vivo")
            .WithSummary("El proceso responde. No toca nada.");

        g.MapGet("/lista", Listo)
            .WithName("lista")
            .WithSummary("La API puede atender: la base de datos y PostGIS responden.")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<Ok<Lista>> Listo(NpgsqlDataSource fuente, CancellationToken ct)
    {
        try
        {
            await using var c = await fuente.OpenConnectionAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT postgis_lib_version()", c);
            var postgis = await cmd.ExecuteScalarAsync(ct) as string ?? "";
            return TypedResults.Ok(new Lista("lista", postgis));
        }
        catch (NpgsqlException e)
        {
            throw new NoDisponible(e);
        }
    }

    private static string Version { get; } =
        typeof(SaludModulo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";
}
