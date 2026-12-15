using Catastro.Core;
using Catastro.Core.Pagos;
using Dapper;

namespace Catastro.Api.Infra.Postgres;

internal sealed record IntentoCargo(string OrderId, long OrdenPagoId, string Metodo, string Estado, string? OpenpayId, string Folio);

public sealed partial class PgTx
{
    internal Task PrepararIntento(OrdenPago orden, string orderId, MetodoPago metodo, CancellationToken ct) =>
        Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO pagos.intento_cargo (order_id, orden_pago_id, tramite_id, metodo, estado)
            VALUES (@orderId, @orden, @tramite, @metodo::catalogo.metodo_pago, 'preparado')
            """, new { orderId, orden = orden.Id.Valor, tramite = orden.TramiteId.Valor, metodo = metodo.Texto() }, ct));

    internal async Task<bool> CambiarIntento(string orderId, string anterior, string estado, CancellationToken ct) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.intento_cargo SET estado = @estado, actualizado_en = clock_timestamp()
             WHERE order_id = @orderId AND estado = @anterior
            """, new { orderId, anterior, estado }, ct)) == 1;

    private const string LeerIntentos = """
        SELECT i.order_id AS OrderId, i.orden_pago_id AS OrdenPagoId, i.metodo::text AS Metodo,
               i.estado AS Estado, i.openpay_id AS OpenpayId, t.folio AS Folio
          FROM pagos.intento_cargo i JOIN tramites.tramite t USING (tramite_id)
        """;

    internal Task<IntentoCargo?> IntentoAbierto(TramiteId tramite, CancellationToken ct) =>
        Conexion.QuerySingleOrDefaultAsync<IntentoCargo>(Cmd(LeerIntentos + """

            WHERE i.tramite_id = @id AND i.estado IN ('preparado', 'enviado', 'revision', 'pendiente')
            """, new { id = tramite.Valor }, ct));

    internal Task<IEnumerable<IntentoCargo>> IntentosPorRecuperar(CancellationToken ct) =>
        Conexion.QueryAsync<IntentoCargo>(Cmd(LeerIntentos + """

            WHERE i.estado IN ('preparado', 'enviado', 'revision') ORDER BY i.actualizado_en, i.order_id
            """, null, ct));

    internal Task<IntentoCargo?> IntentoPorOrden(string orderId, CancellationToken ct) =>
        Conexion.QuerySingleOrDefaultAsync<IntentoCargo>(Cmd(LeerIntentos + """

            WHERE i.order_id = @orderId
            """, new { orderId }, ct));

    internal Task AsociarIntento(string orderId, MetodoPago metodo, CargoPasarela cargo, CancellationToken ct) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.intento_cargo i
               SET openpay_id = @openpayId,
                   estado = CASE
                       WHEN @estado = 'completed' AND o.estado <> 'pagada' THEN 'revision'
                       WHEN @tarjeta AND @estado IN ('charge_pending', 'in_progress') THEN 'pendiente'
                       ELSE 'cerrado'
                   END,
                   actualizado_en = clock_timestamp()
              FROM pagos.orden_pago o, pagos.pago p
             WHERE i.order_id = @orderId AND i.estado IN ('enviado', 'revision', 'pendiente')
               AND (i.openpay_id IS NULL OR i.openpay_id = @openpayId)
               AND o.orden_pago_id = i.orden_pago_id AND p.orden_pago_id = o.orden_pago_id AND p.openpay_id = @openpayId
               AND p.estado::text = @estado
            """, new { orderId, openpayId = cargo.OpenpayId, estado = cargo.Estado.Texto(), tarjeta = metodo == MetodoPago.Tarjeta }, ct));

    internal Task CerrarIntentoConfirmado(string openpayId, CancellationToken ct) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.intento_cargo i
               SET estado = CASE WHEN p.estado = 'completed' AND o.estado <> 'pagada' THEN 'revision' ELSE 'cerrado' END,
                   actualizado_en = clock_timestamp()
              FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
             WHERE i.openpay_id = @openpayId AND i.estado IN ('pendiente', 'revision')
               AND p.openpay_id = i.openpay_id AND p.orden_pago_id = i.orden_pago_id
               AND p.estado NOT IN ('charge_pending', 'in_progress')
            """, new { openpayId }, ct));
}
