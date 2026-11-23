using Catastro.Core;
using Catastro.Core.Estadisticas;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoEstadisticas</c>: agrega <c>cartografia.mv_servicios_predio</c> con el filtro de zona y uso
/// (portado de infra/postgres/estadisticas.rs).
/// </summary>
public sealed partial class PgTx : IRepoEstadisticas
{
    private const string FiltroEstadisticas =
        "(@zona::text IS NULL OR tipo_zona::text = @zona) AND (@uso::text IS NULL OR uso::text = @uso)";

    // Con propiedades y no constructor: Dapper no empata `long?` ni `bigint[]` con los parámetros de un record.
    private sealed class FilaEstadisticasColonia
    {
        public long? ColoniaId { get; init; }
        public string Colonia { get; init; } = "";
        public long Predios { get; init; }
        public long[] Con { get; init; } = [];
    }

    private sealed record FilaEstadisticasCalle(string Calle, string Colonia, long Predios, long Servicios);

    public async Task<(IReadOnlyList<CoberturaColonia> Colonias, IReadOnlyList<CalleServicios> Calles)> ServiciosEstadisticas(
        FiltroServicios filtro, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var args = new
        {
            zona = filtro.Zona is { } z ? EnumBd.Texto(z) : null,
            uso = filtro.Uso is { } u ? EnumBd.Texto(u) : null,
        };
        // Una columna por servicio, en el orden de Servicios.Todos. Las etiquetas salen del enum (no del cliente).
        var columnas = string.Join(", ", Servicios.Todos.Select(s =>
            $"count(*) FILTER (WHERE '{EnumBd.Texto(s)}' = ANY (servicios::text[]))"));
        var colonias = await Conexion.QueryAsync<FilaEstadisticasColonia>(Cmd(
            $"""
            SELECT colonia_id, coalesce(colonia, 'Sin colonia') AS colonia, count(*) AS predios, ARRAY[{columnas}]::bigint[] AS con
              FROM cartografia.mv_servicios_predio WHERE {FiltroEstadisticas} GROUP BY 1, 2
            """,
            args,
            ct));
        // Servicios de una calle (por colonia): los que tiene la mayoría de sus predios.
        var calles = await Conexion.QueryAsync<FilaEstadisticasCalle>(Cmd(
            $"""
            WITH f AS (SELECT * FROM cartografia.mv_servicios_predio WHERE {FiltroEstadisticas}),
                 g AS (SELECT calle_id, calle, coalesce(colonia, 'Sin colonia') AS colonia, count(*) AS predios
                         FROM f GROUP BY 1, 2, 3),
                 s AS (SELECT calle_id, coalesce(colonia, 'Sin colonia') AS colonia, x, count(*) AS n
                         FROM f, unnest(servicios) x GROUP BY 1, 2, 3)
            SELECT g.calle, g.colonia, g.predios, count(s.x) FILTER (WHERE 2 * s.n > g.predios) AS servicios
              FROM g LEFT JOIN s USING (calle_id, colonia)
             GROUP BY g.calle_id, g.calle, g.colonia, g.predios
            """,
            args,
            ct));
        return (
            [.. colonias.Select(c => new CoberturaColonia(c.ColoniaId, c.Colonia, new Cobertura(c.Predios, c.Con)))],
            [.. calles.Select(c => new CalleServicios(c.Calle, c.Colonia, c.Predios, c.Servicios))]);
    }
}
