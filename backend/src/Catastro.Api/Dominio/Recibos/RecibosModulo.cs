using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Recibos;

/// <summary>
/// Recibos del predial por vivienda (RF-40). Quién ve un predio lo decide el RLS de <c>cartografia.predio</c>;
/// aquí solo se exige el permiso.
/// </summary>
public sealed class RecibosModulo : IModulo
{
    private static readonly string[] Ver = ["predio:ver:propios", "predio:ver:instrumento", "predio:ver:todos"];

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGroup("").WithTags("recibos")
            .MapGet("/predios/{uuid}/recibos", RecibosPredio).WithName("recibos_predio")
            .WithSummary("RF-40: historial de recibos del predial. Lo ve quien ve el predio.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
    }

    private static async Task<Ok<RecibosPredio>> RecibosPredio(string uuid, [AsParameters] ConsultaRecibos q, Sesion s, Pg pg, IReloj reloj, CancellationToken ct)
    {
        s.Exigir(Ver.FirstOrDefault(s.Tiene) ?? Ver[0]);
        var predio = Guid.TryParse(uuid, out var u) ? u : throw new NoEncontrado("predio");
        var (recibos, total) = await ServicioRecibos.Consultar(pg, s.Ctx, predio, q.Paginado(), ct);
        var hoy = DateOnly.FromDateTime(reloj.Ahora().UtcDateTime);
        return TypedResults.Ok(new RecibosPredio([.. recibos.Select(r => ReciboPredial.De(r, hoy))], total));
    }
}
