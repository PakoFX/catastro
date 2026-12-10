using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Valores;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Catastro.Api.Dominio.Pagos;

/// <summary>
/// <c>catastro-api pagar FOLIO</c> (<c>make pagar FOLIO=…</c>): solo local y test, con <c>PERMITIR_DEMO=1</c>. Sin las
/// llaves de Openpay ningún SPEI ni pago en tienda se completa (docs/pendientes.md, tarea 10). Esto hace como si el
/// banco o la tienda confirmaran el cargo que ya tiene el expediente: la conciliación de siempre
/// (<see cref="ServicioPagos.ConciliarCargo"/>) avanza el pago, la orden y el trámite, y el worker de la API emite el
/// recibo. Nunca llama a Openpay: usa una <see cref="PasarelaFalsa"/> propia.
/// </summary>
public static class PagoSimulado
{
    private sealed record FilaCargo(string OpenpayId, string OrderId, decimal Monto);

    /// <summary>Confirma el último cargo SPEI o de tienda sin pagar del trámite. <c>null</c> si no hay ninguno.</summary>
    public static async Task<Conciliacion?> Confirmar(NpgsqlDataSource fuente, Configuracion config, string folio, TextWriter salida, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salida);
        var sistema = new PgSistema(fuente);
        FilaCargo? cargo;
        await using (var tx = await sistema.Iniciar(Contexto.Sistema(), ct))
        {
            cargo = await tx.Conexion.QuerySingleOrDefaultAsync<FilaCargo>(new CommandDefinition(
                """
                SELECT p.openpay_id, o.order_id, o.monto
                  FROM pagos.pago p
                  JOIN pagos.orden_pago o USING (orden_pago_id)
                  JOIN tramites.tramite t USING (tramite_id)
                 WHERE t.folio = @folio AND o.estado = 'pendiente' AND p.estado = 'in_progress'
                 ORDER BY p.creado_en DESC
                 LIMIT 1
                """,
                new { folio },
                tx.Tx,
                cancellationToken: ct));
            await tx.Confirmar(ct);
        }
        if (cargo is null)
        {
            await salida.WriteLineAsync(
                $"{folio}: no tiene una referencia SPEI o de tienda pendiente. Si falta, genérala en «Pagar» o, para un expediente sin cuenta, desde la bandeja.");
            return null;
        }

        var pasarela = new PasarelaFalsa();
        pasarela.Sembrar(cargo.OrderId, new CargoPasarela(cargo.OpenpayId, EstadoCargo.Completed, Dinero.Nuevo(cargo.Monto)));
        var pagos = new ServicioPagos(new Pg(fuente), sistema, pasarela, new RelojSistema(), new ArchivosEnMemoria(),
            new Typst(NullLogger<Typst>.Instance), config);
        var r = await pagos.ConciliarCargo(Contexto.Sistema(), cargo.OpenpayId, ct);
        await salida.WriteLineAsync(r is Conciliacion.Avanzo
            ? $"{folio}: pago de {cargo.Monto:0.00} confirmado. El recibo lo emite la API cuando está corriendo."
            : $"{folio}: el pago no avanzó ({r.GetType().Name}). Revisa la conciliación en la pantalla de pagos.");
        return r;
    }
}
