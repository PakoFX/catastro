using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Dapper;
using Npgsql;

namespace Catastro.Api.Dominio.Ordenes;

/// <summary>
/// <c>catastro-api vencer-plazo FOLIO</c> (<c>make vencer-plazo FOLIO=…</c>): solo local y test, con
/// <c>PERMITIR_DEMO=1</c>. Termina ayer el plazo de oposición de un cambio de propietario, para probar la autorización
/// sin esperar 15 días hábiles (#1065). No autoriza nada: lo demás lo sigue decidiendo el Director.
/// </summary>
public static class PlazoSimulado
{
    /// <summary><c>false</c> si el trámite no tiene un plazo de oposición corriendo.</summary>
    public static async Task<bool> Vencer(NpgsqlDataSource fuente, string folio, TextWriter salida, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salida);
        await using var tx = await new PgSistema(fuente).Iniciar(Contexto.Sistema(), ct);
        var n = await tx.Conexion.ExecuteAsync(new CommandDefinition(
            """
            UPDATE tramites.oposicion o SET plazo = catalogo.hoy() - 1
              FROM tramites.tramite t
             WHERE t.tramite_id = o.tramite_id AND t.folio = @folio AND o.plazo >= catalogo.hoy()
            """,
            new { folio },
            tx.Tx,
            cancellationToken: ct));
        await tx.Confirmar(ct);
        await salida.WriteLineAsync(n == 1
            ? $"{folio}: el plazo de oposición terminó ayer. El Director ya puede autorizar si no hay oposiciones sin resolver."
            : $"{folio}: no tiene un plazo de oposición corriendo.");
        return n == 1;
    }
}
