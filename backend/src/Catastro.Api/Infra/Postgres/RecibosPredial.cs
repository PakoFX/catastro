using Catastro.Core;
using Catastro.Core.Recibos;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// <c>IRepoRecibosPredial</c>: el predial de un predio (<c>padron.v_recibos_predio</c>, que respeta el RLS de
/// <c>cartografia.predio</c>).
/// </summary>
public sealed partial class PgTx : IRepoRecibosPredial
{
    /// <summary>Fila de la vista con el periodo partido en fechas (<c>fin</c> exclusivo).</summary>
    private sealed class FilaReciboPredial
    {
        public string NumeroCuenta { get; init; } = "";
        public DateOnly Inicio { get; init; }
        public DateOnly Fin { get; init; }
        public DateOnly FechaEmision { get; init; }
        public DateOnly FechaLimite { get; init; }
        public decimal Importe { get; init; }
        public string Estado { get; init; } = "";
        public DateOnly? PagadoEn { get; init; }

        public Recibo Dominio() => new(NumeroCuenta, Inicio, Fin, FechaEmision, FechaLimite, Dinero.Nuevo(Importe),
            EnumBd.Parse<EstadoRecibo>(Estado), PagadoEn);
    }

    public async Task<PredioId?> PredioDeRecibos(Guid uuid, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT predio_id FROM cartografia.predio WHERE uuid_publico = @uuid", new { uuid }, ct)) is { } id
            ? new PredioId(id)
            : null;

    public async Task<(IReadOnlyList<Recibo> Recibos, long Total)> RecibosPredial(PredioId predio, Pagina pagina, CancellationToken ct = default)
    {
        var args = new { predio = predio.Valor, limite = pagina.Limite, desplazamiento = pagina.Desplazamiento };
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd(
            "SELECT count(*) FROM padron.v_recibos_predio WHERE predio_id = @predio AND servicio = 'predial'", args, ct));
        var filas = await Conexion.QueryAsync<FilaReciboPredial>(Cmd(
            """
            SELECT coalesce(numero_cuenta, '') AS numero_cuenta, lower(periodo) AS inicio, upper(periodo) AS fin,
                   fecha_emision, fecha_limite, importe, estado, pagado_en
              FROM padron.v_recibos_predio
             WHERE predio_id = @predio AND servicio = 'predial'
             ORDER BY lower(periodo) DESC
             LIMIT @limite OFFSET @desplazamiento
            """,
            args,
            ct));
        return ([.. filas.Select(f => f.Dominio())], total);
    }
}
