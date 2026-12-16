using Catastro.Api.Dominio.Pagos;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// Pagos sobre la transacción (portado de infra/postgres/{pagos,recibos}.rs): bandeja del webhook, órdenes,
/// cargos, conciliación diaria y recibo oficial.
/// </summary>
public sealed partial class PgTx
{
    // -----------------------------------------------------------------
    // Bandeja del webhook y estados del cargo (RF-PAG-05)
    // -----------------------------------------------------------------

    /// <summary>Idempotente por (tipo, openpay_id): un reenvío no inserta ni encola nada. <c>true</c> si era nuevo.</summary>
    internal async Task<bool> RegistrarWebhook(string tipo, string openpayId, DatosCargoWebhook datos, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            INSERT INTO pagos.webhook_evento (tipo, openpay_id, cuerpo)
            VALUES (@tipo, @openpayId, jsonb_strip_nulls(jsonb_build_object(
                'status', @Estado::text, 'amount', @Importe::numeric, 'order_id', @OrdenId::text)))
            ON CONFLICT (tipo, openpay_id) DO NOTHING RETURNING webhook_id
            """,
            new { tipo, openpayId, datos.Estado, datos.Importe, datos.OrdenId },
            ct)) is not null;

    /// <summary>Marca procesados los eventos pendientes de ese cargo, con el error si lo hubo.</summary>
    public Task CerrarWebhooks(string openpayId, string? error, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE pagos.webhook_evento SET procesado_en = now(), error = @error WHERE openpay_id = @openpayId AND procesado_en IS NULL",
            new { openpayId, error },
            ct));

    private sealed record FilaWebhook(long WebhookId, string Tipo, string OpenpayId, DateTime RecibidoEn, DateTime? ProcesadoEn, string? Error);

    public async Task<(IReadOnlyList<EventoWebhook> Elementos, long Total)> ListarWebhooks(Pagina pagina, CancellationToken ct = default)
    {
        var filas = await Conexion.QueryAsync<FilaWebhook>(Cmd(
            """
            SELECT webhook_id, tipo, openpay_id, recibido_en, procesado_en, error FROM pagos.webhook_evento
             ORDER BY recibido_en DESC, webhook_id DESC LIMIT @limite OFFSET @desplazamiento
            """,
            new { limite = pagina.Limite, desplazamiento = pagina.Desplazamiento },
            ct));
        var total = await Conexion.ExecuteScalarAsync<long>(Cmd("SELECT count(*) FROM pagos.webhook_evento", null, ct));
        return ([.. filas.Select(f => new EventoWebhook(
            new WebhookId(f.WebhookId), f.Tipo, f.OpenpayId, Utc(f.RecibidoEn), f.ProcesadoEn is { } p ? Utc(p) : null, f.Error))], total);
    }

    private sealed record FilaPago(long PagoId, long OrdenPagoId, string Estado);

    /// <summary>Al conciliar se bloquea la fila para serializar los webhooks del mismo cargo.</summary>
    public async Task<PagoRegistrado?> BuscarPago(string openpayId, bool bloquear, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPago>(Cmd(
            $"SELECT pago_id, orden_pago_id, estado::text AS estado FROM pagos.pago WHERE openpay_id = @openpayId{(bloquear ? " FOR UPDATE" : "")}",
            new { openpayId },
            ct));
        return f is null ? null : new PagoRegistrado(new PagoId(f.PagoId), new OrdenPagoId(f.OrdenPagoId), EnumBd.Parse<EstadoCargo>(f.Estado));
    }

    /// <summary>
    /// #643 y #761: un cargo completado que Openpay reporta devuelto. Cancela su recibo y su documento (y limpia
    /// <c>folio_recibo</c> si apuntaba a ese recibo). Solo revierte el abono del predial cuando no queda otro pago
    /// completado por el monto de la orden ni un recibo vigente; si otro pago completado sigue cubriendo la orden sin
    /// recibo vigente, lo devuelve para encolar su recibo sustituto.
    /// </summary>
    public async Task<(bool PredialRevertido, PagoId? PagoSustituto)> AnularPorReembolso(PagoId pago, CancellationToken ct = default)
    {
        await Conexion.ExecuteAsync(Cmd(
            """
            WITH r AS (UPDATE pagos.recibo_oficial
                          SET cancelado_en = now(), motivo_cancelacion = 'Cargo devuelto en Openpay'
                        WHERE pago_id = @pago AND cancelado_en IS NULL
                       RETURNING documento_emitido_id, motivo_cancelacion, folio),
                 d AS (UPDATE tramites.documento_emitido d
                          SET estado = 'cancelado', cancelado_en = now(), motivo_cancelacion = r.motivo_cancelacion
                         FROM r WHERE d.documento_emitido_id = r.documento_emitido_id AND d.estado = 'vigente')
            UPDATE padron.historial_predial h
               SET folio_recibo = NULL
              WHERE h.folio_recibo IN (SELECT folio FROM r)
            """,
            new { pago = pago.Valor },
            ct));

        var revertido = await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE padron.historial_predial h
               SET pagado = h.pagado - c.monto,
                   fecha_pago = CASE WHEN h.pagado - c.monto = 0 THEN NULL ELSE h.fecha_pago END
              FROM pagos.pago p
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
             WHERE p.pago_id = @pago
               AND o.estado = 'pagada'
               AND p.monto = o.monto
               AND c.historial_id = h.historial_id
               AND h.pagado >= c.monto
               AND NOT EXISTS (
                   SELECT 1 FROM pagos.pago p2
                    WHERE p2.orden_pago_id = o.orden_pago_id
                      AND p2.pago_id <> p.pago_id
                      AND p2.estado = 'completed'
                      AND p2.monto = o.monto)
               AND NOT EXISTS (
                   SELECT 1 FROM pagos.recibo_oficial r2
                     JOIN pagos.pago p2 USING (pago_id)
                    WHERE p2.orden_pago_id = o.orden_pago_id
                      AND r2.cancelado_en IS NULL)
            """,
            new { pago = pago.Valor },
            ct)) > 0;

        if (revertido)
        {
            return (true, null);
        }

        var sustituto = await Conexion.QuerySingleOrDefaultAsync<long?>(Cmd(
            """
            SELECT p2.pago_id
              FROM pagos.pago p
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN pagos.pago p2 ON p2.orden_pago_id = o.orden_pago_id
             WHERE p.pago_id = @pago
               AND o.estado = 'pagada'
               AND p2.pago_id <> p.pago_id
               AND p2.estado = 'completed'
               AND p2.monto = o.monto
               AND NOT EXISTS (
                   SELECT 1 FROM pagos.recibo_oficial r2
                     JOIN pagos.pago p3 USING (pago_id)
                    WHERE p3.orden_pago_id = o.orden_pago_id
                      AND r2.cancelado_en IS NULL)
             ORDER BY p2.completado_en, p2.pago_id
             LIMIT 1
            """,
            new { pago = pago.Valor },
            ct));

        return (false, sustituto is { } id ? new PagoId(id) : null);
    }

    /// <summary>Guarda lo que confirmó Openpay; <c>completado_en</c> al pasar a <c>completed</c>.</summary>

    public Task ActualizarPago(PagoId id, CargoPasarela cargo, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.pago
               SET estado = @estado::text::catalogo.estado_pago,
                   monto = CASE WHEN @estado = 'completed' THEN @monto ELSE monto END,
                   autorizacion = coalesce(@autorizacion, autorizacion),
                   error_code = coalesce(@errorCode, error_code),
                   completado_en = CASE WHEN @estado = 'completed' THEN coalesce(completado_en, clock_timestamp()) ELSE completado_en END
             WHERE pago_id = @id
            """,
            new { id = id.Valor, estado = cargo.Estado.Texto(), monto = cargo.Monto.ComoDecimal, autorizacion = cargo.Autorizacion, errorCode = cargo.ErrorCode },
            ct));

    /// <summary>
    /// #642: al pagarse la orden, marca cancelados en local los demás cargos abiertos (SPEI/tienda/3DS) de esa orden
    /// para que dejen de contar como abiertos; si alguno se cobra después en Openpay, pasará a <c>completed</c> como discrepancia.
    /// </summary>
    public Task CancelarOtrosCargosAbiertos(OrdenPagoId orden, PagoId pagado, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.pago
               SET estado = 'cancelled'
             WHERE orden_pago_id = @orden
               AND pago_id <> @pagado
               AND estado IN ('in_progress', 'charge_pending')
            """,
            new { orden = orden.Valor, pagado = pagado.Valor },
            ct));

    private sealed record FilaOrden(long OrdenPagoId, long TramiteId, string OrderId, decimal Monto, DateTime FechaLimite, string Estado);

    public Task<OrdenPago?> OrdenParaActualizar(OrdenPagoId id, CancellationToken ct = default) =>
        LeerOrden(id, bloquear: true, ct);

    internal Task<OrdenPago?> OrdenParaConsultar(OrdenPagoId id, CancellationToken ct) =>
        LeerOrden(id, bloquear: false, ct);

    private async Task<OrdenPago?> LeerOrden(OrdenPagoId id, bool bloquear, CancellationToken ct)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaOrden>(Cmd(
            $"""
            SELECT orden_pago_id, tramite_id, order_id, monto, fecha_limite, estado::text AS estado
              FROM pagos.orden_pago WHERE orden_pago_id = @id{(bloquear ? " FOR UPDATE" : "")}
            """,
            new { id = id.Valor },
            ct));
        return f is null ? null : new OrdenPago(
            new OrdenPagoId(f.OrdenPagoId), new TramiteId(f.TramiteId), f.OrderId, Dinero.Nuevo(f.Monto), Utc(f.FechaLimite),
            EnumBd.Parse<EstadoOrdenPago>(f.Estado));
    }

    public async Task<OrdenPagoId?> OrdenDePasarela(string orderId, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            SELECT orden_pago_id FROM pagos.orden_pago
             WHERE order_id IN (@orderId, @baseId)
             ORDER BY (order_id = @orderId) DESC LIMIT 1
            """,
            new { orderId, baseId = Cobro.OrderIdBase(orderId) },
            ct)) is { } id ? new OrdenPagoId(id) : null;

    public Task GuardarOrden(OrdenPago orden, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            "UPDATE pagos.orden_pago SET estado = @estado::text::catalogo.estado_orden_pago WHERE orden_pago_id = @id",
            new { id = orden.Id.Valor, estado = orden.Estado.Texto() },
            ct));

    // -----------------------------------------------------------------
    // Cobro (RF-PAG-01..04)
    // -----------------------------------------------------------------

    private sealed record FilaTarifa(long TarifaId, string Concepto, decimal Monto, string UnidadCobro, decimal? BaseM2, decimal? BloqueM2);

    public async Task<IReadOnlyList<Concepto>> ConceptosVigentes(TipoTramite tipo, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaTarifa>(Cmd(
            """
            SELECT tarifa_id, concepto, monto, unidad_cobro, base_m2, bloque_m2 FROM catalogo.tarifa
             WHERE tipo_tramite::text = @tipo AND vigencia @> (now() AT TIME ZONE 'America/Mexico_City')::date
             ORDER BY tarifa_id
            """,
            new { tipo = tipo.Texto() },
            ct))).Select(t => new Concepto(t.TarifaId, t.Concepto, Dinero.Nuevo(t.Monto), t.UnidadCobro)
            {
                BaseM2 = t.BaseM2,
                BloqueM2 = t.BloqueM2,
            })];

    public Task<decimal?> SuperficieDeclaradaAlta(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteScalarAsync<decimal?>(Cmd(
            """
            SELECT CASE WHEN count(*) = 1 AND bool_and(NOT p.exento) THEN max(p.superficie_m2) FILTER (WHERE NOT p.superficie_medida) END
              FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
             WHERE tp.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));

    private sealed record FilaDiferencia(decimal? DeclaradaM2, decimal? MedidaM2, decimal? BaseM2, decimal? BloqueM2, int Bloques);

    /// <summary>
    /// #490: con qué se explica la orden de la diferencia de un alta (RF-MOV-08). Null si la orden más reciente no es una
    /// diferencia: no es alta, no hay un pago anterior o no trae bloques adicionales. Sin transacción la usa el worker del correo.
    /// </summary>
    public static async Task<DiferenciaSuperficie?> DiferenciaDelAlta(NpgsqlConnection c, NpgsqlTransaction? tx, long tramite, CancellationToken ct)
    {
        var f = await c.QuerySingleOrDefaultAsync<FilaDiferencia>(new CommandDefinition(
            """
            WITH o AS (SELECT o.orden_pago_id FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id)
                        WHERE o.tramite_id = @id AND t.tipo = 'alta' ORDER BY o.orden_pago_id DESC LIMIT 1),
                 v AS (SELECT * FROM catalogo.tarifa WHERE tipo_tramite = 'alta'
                          AND vigencia @> (now() AT TIME ZONE 'America/Mexico_City')::date)
            SELECT (SELECT CASE WHEN count(*) = 1 AND NOT bool_or(p.superficie_medida) THEN max(p.superficie_m2) END
                      FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id) WHERE tp.tramite_id = @id) AS declarada_m2,
                   (SELECT round(ST_Area(ST_Transform(op.lotes[1], 32615))::numeric, 2)
                      FROM tramites.orden_trabajo ot JOIN tramites.ot_predio op USING (ot_id)
                     WHERE ot.tramite_id = @id AND cardinality(op.lotes) > 0 ORDER BY ot.ot_id DESC, op.rol DESC LIMIT 1) AS medida_m2,
                   (SELECT max(base_m2) FROM v) AS base_m2,
                   (SELECT max(bloque_m2) FROM v) AS bloque_m2,
                   (SELECT coalesce(sum(round(oc.monto / nullif(ta.monto, 0))), 0)::int
                      FROM pagos.orden_pago_concepto oc JOIN catalogo.tarifa ta ON ta.tarifa_id = oc.tarifa_id AND ta.bloque_m2 IS NOT NULL
                     WHERE oc.orden_pago_id = o.orden_pago_id) AS bloques
              FROM o
             WHERE EXISTS (SELECT 1 FROM pagos.orden_pago x
                            WHERE x.tramite_id = @id AND x.estado = 'pagada' AND x.orden_pago_id < o.orden_pago_id)
            """,
            new { id = tramite },
            tx,
            cancellationToken: ct));
        return f is { MedidaM2: { } medida, BaseM2: { } baseM2, BloqueM2: { } bloque, Bloques: > 0 }
            ? new DiferenciaSuperficie(f.DeclaradaM2, medida, baseM2, bloque, f.Bloques)
            : null;
    }

    public Task<DiferenciaSuperficie?> DiferenciaDelAlta(TramiteId tramite, CancellationToken ct = default) =>
        DiferenciaDelAlta(Conexion, Tx, tramite.Valor, ct);

    private sealed record FilaTrazoCobro(long OtId, decimal? AreaM2, int? BloquesPropuestos);

    /// <summary>
    /// #490: la orden de trabajo del trámite, el área del lote que trazó el Gestor y los bloques de superficie adicional
    /// que trae la propuesta por autorizar. Sirve para enlazar al trazo y avisar al Director si algo no cuadra.
    /// </summary>
    public async Task<(long OtId, decimal? AreaM2, int? BloquesPropuestos)?> TrazoDelCobro(TramiteId tramite, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<FilaTrazoCobro>(Cmd(
            """
            SELECT ot.ot_id,
                   (SELECT round(ST_Area(ST_Transform(op.lotes[1], 32615))::numeric, 2) FROM tramites.ot_predio op
                     WHERE op.ot_id = ot.ot_id AND cardinality(op.lotes) > 0 ORDER BY op.rol DESC LIMIT 1) AS area_m2,
                   (SELECT coalesce(sum(round(c.monto / nullif(t.monto, 0))), 0)::int
                      FROM pagos.orden_pago o JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
                      JOIN catalogo.tarifa t ON t.tarifa_id = c.tarifa_id AND t.bloque_m2 IS NOT NULL
                     WHERE o.orden_pago_id = (SELECT max(x.orden_pago_id) FROM pagos.orden_pago x
                                               WHERE x.tramite_id = @id AND x.estado = 'por_autorizar')) AS bloques_propuestos
              FROM tramites.orden_trabajo ot WHERE ot.tramite_id = @id ORDER BY ot.ot_id DESC LIMIT 1
            """,
            new { id = tramite.Valor },
            ct)) is { } f ? (f.OtId, f.AreaM2, f.BloquesPropuestos) : null;

    /// <summary>La orden más reciente del trámite (cualquier estado), bloqueada.</summary>
    public async Task<OrdenPago?> OrdenDelTramite(TramiteId tramite, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            "SELECT orden_pago_id FROM pagos.orden_pago WHERE tramite_id = @id ORDER BY orden_pago_id DESC LIMIT 1",
            new { id = tramite.Valor },
            ct)) is { } orden
            ? await OrdenParaActualizar(new OrdenPagoId(orden), ct)
            : null;

    public async Task<OrdenPago> CrearOrden(TramiteId tramite, IReadOnlyList<Concepto> conceptos, Dinero monto, DateTimeOffset fechaLimite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conceptos);
        var orderId = $"OP{Guid.CreateVersion7():N}";
        var id = await Conexion.ExecuteScalarAsync<long>(Cmd(
            "INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite) VALUES (@tramite, @orderId, @monto, @fechaLimite) RETURNING orden_pago_id",
            new { tramite = tramite.Valor, orderId, monto = monto.ComoDecimal, fechaLimite },
            ct));
        await GuardarConceptos(id, conceptos, ct);
        return new OrdenPago(new OrdenPagoId(id), tramite, orderId, monto, fechaLimite, EstadoOrdenPago.Pendiente);
    }

    private sealed record FilaPropuesta(long OrdenPagoId, long? PropuestaPor, string? Observaciones);

    private sealed record FilaConceptoOrden(long TarifaId, string Descripcion, decimal Monto, string UnidadCobro, long? HistorialId,
        decimal? PredialImporteBase, decimal? PredialRecargos, decimal? PredialDescuentos, decimal? PredialAbonosAnteriores,
        decimal? PrecioPorLote);

    private static DesglosePredial? LeerDesglosePredial(decimal? importeBase, decimal? recargos, decimal? descuentos, decimal? abonos) =>
        importeBase is { } monto ? new DesglosePredial(monto, recargos!.Value, descuentos!.Value, abonos!.Value) : null;

    /// <summary>Renglones registrados al crear la orden, en su orden original.</summary>
    public async Task<IReadOnlyList<Concepto>> ConceptosDeOrden(OrdenPagoId orden, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaConceptoOrden>(Cmd(
            """
            SELECT coalesce(c.tarifa_id, 0) AS tarifa_id, c.descripcion, c.monto, coalesce(t.unidad_cobro, 'MXN') AS unidad_cobro, c.historial_id,
                   c.predial_importe_base, c.predial_recargos, c.predial_descuentos, c.predial_abonos_anteriores,
                   CASE WHEN t.tipo_tramite = 'subdivision' AND t.unidad_cobro = 'MXN' AND t.monto > 0
                             AND c.monto > t.monto AND mod(c.monto, nullif(t.monto, 0)) = 0
                             AND c.descripcion = t.concepto || ' × ' || div(c.monto, nullif(t.monto, 0))::text
                        THEN t.monto END AS precio_por_lote
              FROM pagos.orden_pago_concepto c LEFT JOIN catalogo.tarifa t USING (tarifa_id)
             WHERE c.orden_pago_id = @id ORDER BY c.renglon
            """,
            new { id = orden.Valor },
            ct))).Select(c => new Concepto(c.TarifaId, c.Descripcion, Dinero.Nuevo(c.Monto), c.UnidadCobro, c.HistorialId)
            {
                DesglosePredial = LeerDesglosePredial(c.PredialImporteBase, c.PredialRecargos, c.PredialDescuentos, c.PredialAbonosAnteriores),
                PrecioPorLote = c.PrecioPorLote is { } precio ? Dinero.Nuevo(precio) : null,
            })];

    /// <summary>La orden más reciente del trámite con su autor y sus conceptos (RF-COB-01).</summary>
    public Task<PropuestaCobro?> PropuestaCobro(TramiteId tramite, CancellationToken ct = default) =>
        PropuestaCobro(tramite, bloquear: true, ct);

    public async Task<PropuestaCobro?> PropuestaCobro(TramiteId tramite, bool bloquear, CancellationToken ct)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaPropuesta>(Cmd(
            """
            SELECT orden_pago_id, (SELECT x.propuesta_por FROM pagos.orden_pago x WHERE x.tramite_id = o.tramite_id AND x.propuesta_por IS NOT NULL
                     ORDER BY x.orden_pago_id DESC LIMIT 1) AS propuesta_por,
                   observaciones
              FROM pagos.orden_pago o WHERE tramite_id = @id ORDER BY orden_pago_id DESC LIMIT 1
            """,
            new { id = tramite.Valor },
            ct));
        if (f is null || await LeerOrden(new OrdenPagoId(f.OrdenPagoId), bloquear, ct) is not { } orden)
        {
            return null;
        }
        var conceptos = await ConceptosDeOrden(orden.Id, ct);
        return new PropuestaCobro(orden, f.PropuestaPor is { } p ? new UsuarioId(p) : null, f.Observaciones, conceptos);
    }

    /// <summary>Deja la orden «por autorizar» con su autor. La fecha límite real se fija al autorizar.</summary>
    public async Task ProponerOrden(TramiteId tramite, IReadOnlyList<Concepto> conceptos, Dinero monto, UsuarioId por, DateTimeOffset limite, CancellationToken ct = default)
    {
        var id = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO pagos.orden_pago (tramite_id, order_id, monto, fecha_limite, estado, propuesta_por)
            VALUES (@tramite, @orderId, @monto, @limite, 'por_autorizar', @por) RETURNING orden_pago_id
            """,
            new { tramite = tramite.Valor, orderId = $"OP{Guid.CreateVersion7():N}", monto = monto.ComoDecimal, limite, por = por.Valor },
            ct));
        await GuardarConceptos(id, conceptos, ct);
    }

    public Task DecidirOrden(OrdenPago orden, UsuarioId por, DateTimeOffset limite, string? observaciones, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orden);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.orden_pago SET estado = @estado::text::catalogo.estado_orden_pago, autorizada_por = @por, fecha_limite = @limite,
                   observaciones = @observaciones
             WHERE orden_pago_id = @id
            """,
            new { id = orden.Id.Valor, estado = orden.Estado.Texto(), por = por.Valor, limite, observaciones },
            ct));
    }

    /// <summary>Un alta que no procede cierra su borrador como baja.</summary>
    public Task CerrarBorradores(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE cartografia.predio SET estado = 'baja'
             WHERE estado = 'en_tramite' AND predio_id IN (SELECT predio_id FROM tramites.tramite_predio WHERE tramite_id = @id)
            """,
            new { id = tramite.Valor },
            ct));

    /// <summary>El movimiento se rechazó: sus cobros pendientes ya no se pagan.</summary>
    public Task ExpirarOrdenes(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.orden_pago
               SET estado = CASE WHEN estado = 'pendiente' THEN 'expirada' ELSE 'cancelada' END::catalogo.estado_orden_pago,
                   autorizada_por = CASE WHEN estado = 'pendiente' THEN autorizada_por ELSE seguridad.usuario_actual() END
             WHERE tramite_id = @id AND estado IN ('pendiente', 'por_autorizar')
            """,
            new { id = tramite.Valor },
            ct));

    private async Task GuardarConceptos(long orden, IReadOnlyList<Concepto> conceptos, CancellationToken ct)
    {
        for (var i = 0; i < conceptos.Count; i++)
        {
            var c = conceptos[i];
            var d = c.DesglosePredial;
            await Conexion.ExecuteAsync(Cmd(
                """
                INSERT INTO pagos.orden_pago_concepto
                    (orden_pago_id, renglon, tarifa_id, historial_id, descripcion, monto,
                     predial_importe_base, predial_recargos, predial_descuentos, predial_abonos_anteriores)
                VALUES (@orden, @renglon, @tarifa, @historial, @descripcion, @monto, @basePredial, @recargos, @descuentos, @abonos)
                """,
                new
                {
                    orden,
                    renglon = (short)(i + 1),
                    tarifa = c.HistorialId is null ? c.TarifaId : (long?)null,
                    historial = c.HistorialId,
                    descripcion = c.Descripcion,
                    monto = c.Monto.ComoDecimal,
                    basePredial = d?.ImporteBase,
                    recargos = d?.Recargos,
                    descuentos = d?.Descuentos,
                    abonos = d?.AbonosAnteriores,
                },
                ct));
        }
    }

    private sealed record FilaContribuyente(string Contribuyente, string? Curp, string? Clave);

    /// <summary>Para imprimir la orden: (contribuyente, CURP, clave del primer predio).</summary>
    public async Task<(string Contribuyente, string? Curp, string? Clave)> ContribuyenteDelTramite(TramiteId tramite, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleAsync<FilaContribuyente>(Cmd(
            """
            SELECT coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS contribuyente,
                   pe.curp::text AS curp,
                   (SELECT p.clave_catastral::text FROM tramites.tramite_predio tp JOIN cartografia.predio p USING (predio_id)
                     WHERE tp.tramite_id = t.tramite_id ORDER BY tp.predio_id LIMIT 1) AS clave
              FROM tramites.tramite t JOIN padron.persona pe ON pe.persona_id = t.titular_id
             WHERE t.tramite_id = @id
            """,
            new { id = tramite.Valor },
            ct));
        return (f.Contribuyente, f.Curp, f.Clave);
    }

    private sealed record FilaCargo(string OpenpayId, string Metodo, string Estado, decimal Monto, string? Referencia, string? UrlComprobante, DateTime CreadoEn, int? ErrorCode);

    private sealed record FilaCargoHistorico(decimal Monto, string Metodo, string Estado, DateTime? CompletadoEn, string? Devolucion);

    private sealed record FilaConfirmacion(string Metodo, decimal Monto, DateTime? CompletadoEn, string? Folio, Guid? CodigoVerificacion, bool Cancelado);

    /// <summary>Prefiere el cargo con recibo vigente; antes de emitirse, el primer cobro válido por el total de la orden.</summary>
    internal async Task<ConfirmacionPago?> ConfirmacionDeOrden(OrdenPago orden, CancellationToken ct)
    {
        var fila = await Conexion.QuerySingleOrDefaultAsync<FilaConfirmacion>(Cmd(
            """
            SELECT p.metodo::text, p.monto, p.completado_en, r.folio, r.codigo_verificacion,
                   r.cancelado_en IS NOT NULL AS cancelado
              FROM pagos.pago p LEFT JOIN pagos.recibo_oficial r USING (pago_id)
             WHERE p.orden_pago_id = @id AND p.monto = @monto
               AND ((p.estado = 'completed' AND p.resuelto_en IS NULL) OR r.folio IS NOT NULL)
             ORDER BY (r.folio IS NOT NULL AND r.cancelado_en IS NULL) DESC,
                      (p.estado = 'completed') DESC, p.completado_en NULLS LAST, p.pago_id
             LIMIT 1
            """, new { id = orden.Id.Valor, monto = orden.Monto.ComoDecimal }, ct));
        return fila is null ? null : new(
            fila.Metodo, Dinero.Nuevo(fila.Monto), fila.CompletadoEn is { } fecha ? Utc(fecha) : null,
            fila.Folio is { } folio && fila.CodigoVerificacion is { } uuid ? new ReciboTramite(folio, uuid, fila.Cancelado) : null);
    }

    public async Task<IReadOnlyList<CargoHistorico>> HistorialDePagos(TramiteId tramite, CancellationToken ct) =>
        [.. (await Conexion.QueryAsync<FilaCargoHistorico>(Cmd(
            """
            SELECT p.monto, p.metodo::text, p.estado::text, p.completado_en,
                   CASE WHEN p.estado = 'refunded' THEN 'hecha'
                        WHEN p.devolucion_pedida_en IS NOT NULL AND p.resuelto_en IS NOT NULL THEN 'sin_confirmacion'
                        WHEN p.devolucion_pedida_en IS NOT NULL THEN 'en_proceso' END AS devolucion
              FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
             WHERE o.tramite_id = @id AND p.estado IN ('completed', 'refunded')
             ORDER BY coalesce(p.completado_en, p.creado_en) DESC, p.pago_id DESC
            """, new { id = tramite.Valor }, ct))).Select(f => new CargoHistorico(
                Dinero.Nuevo(f.Monto), f.Metodo, f.Estado, f.CompletadoEn is { } fecha ? Utc(fecha) : null, f.Devolucion))];

    /// <summary>Cargos de la orden, del más reciente al más viejo.</summary>
    public async Task<IReadOnlyList<CargoResumen>> Cargos(OrdenPagoId orden, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaCargo>(Cmd(
            """
            SELECT openpay_id, metodo::text AS metodo, estado::text AS estado, monto, referencia, url_comprobante, creado_en, error_code
              FROM pagos.pago WHERE orden_pago_id = @id ORDER BY pago_id DESC
            """,
            new { id = orden.Valor },
            ct))).Select(p => new CargoResumen(
                p.OpenpayId, EnumBd.Parse<MetodoPago>(p.Metodo), EnumBd.Parse<EstadoCargo>(p.Estado), Dinero.Nuevo(p.Monto),
                p.Referencia, p.UrlComprobante, Utc(p.CreadoEn), p.ErrorCode))];

    /// <summary>Devuelve el id solo si el cargo se registró por primera vez.</summary>
    public async Task<PagoId?> RegistrarCargo(OrdenPagoId orden, MetodoPago metodo, CargoPasarela c, CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<long?>(Cmd(
            """
            INSERT INTO pagos.pago (orden_pago_id, openpay_id, metodo, estado, monto, referencia, url_comprobante,
                                    autorizacion, error_code, completado_en)
            VALUES (@orden, @openpayId, @metodo::text::catalogo.metodo_pago, @estado::text::catalogo.estado_pago, @monto,
                    @referencia, @urlComprobante, @autorizacion, @errorCode, CASE WHEN @estado = 'completed' THEN clock_timestamp() END)
            ON CONFLICT (openpay_id) DO NOTHING
            RETURNING pago_id
            """,
            new
            {
                orden = orden.Valor,
                openpayId = c.OpenpayId,
                metodo = metodo.Texto(),
                estado = c.Estado.Texto(),
                monto = c.Monto.ComoDecimal,
                referencia = c.Referencia,
                urlComprobante = c.UrlComprobante,
                autorizacion = c.Autorizacion,
                errorCode = c.ErrorCode,
            },
            ct)) is { } id ? new PagoId(id) : null;

    private sealed record FilaCliente(string Nombre, string Correo);

    /// <summary>Nombre y correo de quien paga (Openpay los pide en el cargo).</summary>
    public async Task<ClienteCargo?> ClienteDe(UsuarioId usuario, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<FilaCliente>(Cmd(
            """
            SELECT concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno) AS nombre, u.correo::text AS correo
              FROM seguridad.usuario u JOIN padron.persona p USING (persona_id) WHERE u.usuario_id = @u
            """,
            new { u = usuario.Valor },
            ct)) is { } f
            ? new ClienteCargo(f.Nombre, Correo.Nuevo(f.Correo))
            : null;

    /// <summary>Folio de un trámite por su id (los trabajos de la cola solo guardan ids).</summary>
    public Task<string?> FolioDeTramite(TramiteId tramite, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<string?>(Cmd("SELECT folio FROM tramites.tramite WHERE tramite_id = @id", new { id = tramite.Valor }, ct));

    /// <summary>Folio del trámite de la orden (para avanzarlo al confirmarse el pago).</summary>
    public Task<string?> FolioDeOrden(OrdenPagoId orden, CancellationToken ct = default) =>
        Conexion.QuerySingleOrDefaultAsync<string?>(Cmd(
            "SELECT t.folio FROM pagos.orden_pago o JOIN tramites.tramite t USING (tramite_id) WHERE o.orden_pago_id = @id",
            new { id = orden.Valor },
            ct));

    // -----------------------------------------------------------------
    // Conciliación diaria (RF-PAG-07)
    // -----------------------------------------------------------------

    private sealed record FilaCorrida(int Expiradas, int Consultas);

    public Task AgendarConciliacion(CancellationToken ct = default) =>
        Conexion.ExecuteAsync(Cmd(
            """
            SELECT pg_advisory_xact_lock(hashtext('pagos.conciliacion_diaria'));
            INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
            SELECT 'conciliar', '{"tipo": "conciliar"}', pagos.siguiente_conciliacion()
             WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                                WHERE tipo = 'conciliar' AND terminado_en IS NULL AND ejecutar_en > now())
            """,
            null, ct));

    /// <summary>Expira órdenes vencidas y encola las consultas por identificador.</summary>
    public async Task<CorridaConciliacion> ConciliacionDiaria(CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleAsync<FilaCorrida>(Cmd("SELECT expiradas, consultas FROM pagos.conciliacion_diaria()", null, ct));
        return new CorridaConciliacion(r.Expiradas, r.Consultas);
    }

    private sealed record FilaDiscrepancia(long PagoId, string OpenpayId, string Folio, string Metodo, decimal Monto, decimal MontoOrden, DateTime? CompletadoEn, string Motivo, string? Propuesta, long? PropuestaPor, bool RequiereConfirmarDevolucion);

    public async Task<IReadOnlyList<Discrepancia>> Discrepancias(PagoId? pago = null, CancellationToken ct = default) =>
        [.. (await Conexion.QueryAsync<FilaDiscrepancia>(Cmd(
            """
            SELECT d.pago_id, d.openpay_id, d.folio, d.metodo, d.monto, d.monto_orden, d.completado_en, d.motivo,
                   d.propuesta, d.propuesta_por,
                   (p.devolucion_pedida_en IS NOT NULL AND d.metodo IN ('bank_account', 'store')) AS requiere_confirmar_devolucion
              FROM pagos.v_discrepancia d JOIN pagos.pago p USING (pago_id)
             WHERE @pago IS NULL OR d.pago_id = @pago
             ORDER BY d.completado_en DESC NULLS LAST
            """,
            new { pago = pago?.Valor },
            ct))).Select(f => new Discrepancia(
                new PagoId(f.PagoId), f.OpenpayId, f.Folio, f.Metodo, Dinero.Nuevo(f.Monto), Dinero.Nuevo(f.MontoOrden),
                f.CompletadoEn is { } c ? Utc(c) : null, f.Motivo, f.Propuesta,
                f.PropuestaPor is { } q ? new UsuarioId(q) : null, f.RequiereConfirmarDevolucion))];

    public Task<string?> BloquearEstadoPago(PagoId pago, CancellationToken ct) =>
        Conexion.QuerySingleOrDefaultAsync<string>(Cmd(
            "SELECT estado::text FROM pagos.pago WHERE pago_id = @id FOR UPDATE", new { id = pago.Valor }, ct));

    public Task<bool> DevolucionManualSolicitada(PagoId pago, CancellationToken ct) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT devolucion_pedida_en IS NOT NULL AND metodo IN ('bank_account', 'store') FROM pagos.pago WHERE pago_id = @id",
            new { id = pago.Valor }, ct));

    public Task<bool> DevolucionSolicitada(PagoId pago, CancellationToken ct) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT devolucion_pedida_en IS NOT NULL FROM pagos.pago WHERE pago_id = @id",
            new { id = pago.Valor }, ct));

    public Task<bool> ConfirmarDevolucionManual(PagoId pago, string nota, CancellationToken ct) =>
        Conexion.ExecuteScalarAsync<bool>(Cmd(
            "SELECT pagos.registrar_devolucion_manual(@id, @nota)", new { id = pago.Valor, nota }, ct));

    /// <summary>Folios de recibos con una cancelación pedida, del más viejo al más reciente.</summary>
    public async Task<IReadOnlyList<string>> CancelacionesPedidas(CancellationToken ct = default) =>
        [.. await Conexion.QueryAsync<string>(Cmd(
            "SELECT folio FROM pagos.recibo_oficial WHERE cancelacion_motivo IS NOT NULL AND cancelado_en IS NULL ORDER BY cancelacion_pedida_en", null, ct))];

    /// <summary><c>false</c> si ya no estaba entre las discrepancias.</summary>
    public async Task<bool> ProponerResolucion(PagoId pago, UsuarioId por, string propuesta, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.pago SET propuesta = @propuesta, propuesta_por = @por, propuesta_en = now()
             WHERE pago_id = @pago AND pago_id IN (SELECT pago_id FROM pagos.v_discrepancia)
            """,
            new { pago = pago.Valor, por = por.Valor, propuesta },
            ct)) == 1;

    public async Task<bool> DevolverPropuesta(PagoId pago, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            "UPDATE pagos.pago SET propuesta = NULL, propuesta_por = NULL, propuesta_en = NULL WHERE pago_id = @pago AND resuelto_en IS NULL",
            new { pago = pago.Valor },
            ct)) == 1;

    /// <summary><c>false</c> si ya no estaba entre las discrepancias.</summary>
    public async Task<bool> ResolverDiscrepancia(PagoId pago, UsuarioId por, string nota, CancellationToken ct = default) =>
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.pago SET resuelto_en = now(), resuelto_por = @por, nota_resolucion = @nota
             WHERE pago_id = @pago AND pago_id IN (SELECT pago_id FROM pagos.v_discrepancia)
            """,
            new { pago = pago.Valor, por = por.Valor, nota },
            ct)) == 1;

    private sealed record FilaResumenConciliacion(long Abiertos, DateTime? Siguiente);

    /// <summary>Cargos que esperan a Openpay y cuándo corre la siguiente conciliación.</summary>
    public async Task<(long Abiertos, DateTimeOffset? Siguiente)> ResumenConciliacion(CancellationToken ct = default)
    {
        var r = await Conexion.QuerySingleAsync<FilaResumenConciliacion>(Cmd(
            """
            SELECT (SELECT count(*) FROM pagos.pago WHERE estado IN ('in_progress', 'charge_pending')) AS abiertos,
                   (SELECT min(ejecutar_en) FROM auditoria.cola_trabajo WHERE tipo = 'conciliar' AND terminado_en IS NULL) AS siguiente
            """,
            null,
            ct));
        return (r.Abiertos, r.Siguiente is { } s ? Utc(s) : null);
    }

    // -----------------------------------------------------------------
    // Recibo oficial (RF-PAG-06)
    // -----------------------------------------------------------------

    private sealed record FilaRecibo(string Folio, Guid CodigoVerificacion, string PdfStorageKey, bool Cancelado);

    private sealed record FilaReciboOficial(
        long ReciboId, long? DocumentoEmitidoId, string Folio, string FolioTramite, decimal Monto, DateTime EmitidoEn,
        DateTime? CanceladoEn, string? MotivoCancelacion, string? CancelacionMotivo, long? CancelacionPedidaPor);

    /// <summary>Recibo oficial por su folio. Con <paramref name="bloquear"/>, <c>FOR UPDATE</c> para cancelarlo.</summary>
    public async Task<ReciboOficialGuardado?> ReciboOficial(string folio, bool bloquear, CancellationToken ct = default) =>
        await Conexion.QuerySingleOrDefaultAsync<FilaReciboOficial>(Cmd(
            $"""
            SELECT r.recibo_id, r.documento_emitido_id, r.folio, t.folio AS folio_tramite, p.monto, r.emitido_en,
                   r.cancelado_en, r.motivo_cancelacion, r.cancelacion_motivo, r.cancelacion_pedida_por
              FROM pagos.recibo_oficial r
              JOIN pagos.pago p ON p.pago_id = r.pago_id
              JOIN pagos.orden_pago o ON o.orden_pago_id = p.orden_pago_id
              JOIN tramites.tramite t ON t.tramite_id = o.tramite_id
             WHERE r.folio = @folio
            {(bloquear ? "FOR UPDATE OF r" : "")}
            """,
            new { folio },
            ct)) is { } f
            ? new ReciboOficialGuardado(
                f.ReciboId, f.DocumentoEmitidoId, f.Folio, f.FolioTramite, Dinero.Nuevo(f.Monto), Utc(f.EmitidoEn),
                f.CanceladoEn is { } c ? Utc(c) : null, f.MotivoCancelacion, f.CancelacionMotivo,
                f.CancelacionPedidaPor is { } q ? new UsuarioId(q) : null)
            : null;

    public Task PedirCancelacionRecibo(ReciboOficialGuardado recibo, UsuarioId por, string motivo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recibo);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.recibo_oficial SET cancelacion_motivo = @motivo, cancelacion_pedida_por = @por, cancelacion_pedida_en = now()
             WHERE recibo_id = @id
            """,
            new { id = recibo.ReciboId, por = por.Valor, motivo },
            ct));
    }

    /// <summary>Quita la solicitud: el recibo sigue vigente. El motivo del rechazo queda en las observaciones y en la bitácora.</summary>
    public Task RechazarCancelacionRecibo(ReciboOficialGuardado recibo, string motivo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recibo);
        return Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.recibo_oficial SET cancelacion_motivo = NULL, cancelacion_pedida_por = NULL, cancelacion_pedida_en = NULL,
                   observaciones = concat_ws(' · ', observaciones, 'Cancelación rechazada: ' || @motivo)
             WHERE recibo_id = @id
            """,
            new { id = recibo.ReciboId, motivo },
            ct));
    }

    /// <summary>
    /// Marca cancelados el recibo (quién, cuándo y por qué) y su documento firmado, para que el verificador
    /// público lo muestre «cancelado». <c>false</c> si el recibo ya estaba cancelado.
    /// </summary>
    public async Task<bool> CancelarReciboOficial(ReciboOficialGuardado recibo, UsuarioId por, string motivo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recibo);
        var marcado = await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE pagos.recibo_oficial SET cancelado_en = now(), cancelado_por = @por, motivo_cancelacion = @motivo
             WHERE recibo_id = @id AND cancelado_en IS NULL
            """,
            new { id = recibo.ReciboId, por = por.Valor, motivo },
            ct)) == 1;
        if (marcado)
        {
            // RF-PAG-11 (#704): cancelar el recibo cancela el documento ligado: el PDF del propio recibo y la cédula o
            // constancia vigente que se emitió con ese pago. El verificador y el QR la muestran «cancelado».
            await Conexion.ExecuteAsync(Cmd(
                """
                UPDATE tramites.documento_emitido d SET estado = 'cancelado', cancelado_en = now(), motivo_cancelacion = @motivo
                 WHERE d.estado = 'vigente'
                   AND (d.documento_emitido_id = @documento
                        OR (d.tipo IN ('cedula', 'no_adeudo')
                            AND d.tramite_id = (SELECT o.tramite_id
                                                  FROM pagos.recibo_oficial r
                                                  JOIN pagos.pago p USING (pago_id)
                                                  JOIN pagos.orden_pago o USING (orden_pago_id)
                                                 WHERE r.recibo_id = @recibo)))
                """,
                new { documento = recibo.DocumentoEmitidoId, recibo = recibo.ReciboId, motivo },
                ct));
        }
        return marcado;
    }

    private static ReciboEmitido? ARecibo(FilaRecibo? r) => r is null ? null : new(r.Folio, r.CodigoVerificacion, r.PdfStorageKey, r.Cancelado);

    public async Task<ReciboEmitido?> ReciboDePago(PagoId pago, CancellationToken ct = default) =>
        ARecibo(await Conexion.QuerySingleOrDefaultAsync<FilaRecibo>(Cmd(
            "SELECT folio, codigo_verificacion, pdf_storage_key, cancelado_en IS NOT NULL AS cancelado FROM pagos.recibo_oficial WHERE pago_id = @id",
            new { id = pago.Valor },
            ct)));

    /// <summary>El recibo vigente (o cancelado) más reciente del trámite.</summary>
    public Task<ReciboEmitido?> ReciboDelTramite(TramiteId tramite, CancellationToken ct = default) =>
        ReciboDelTramite(tramite, null, ct);

    public async Task<ReciboEmitido?> ReciboDelTramite(TramiteId tramite, string? folioRecibo, CancellationToken ct = default) =>
        ARecibo(await Conexion.QuerySingleOrDefaultAsync<FilaRecibo>(Cmd(
            """
            SELECT r.folio, r.codigo_verificacion, r.pdf_storage_key, r.cancelado_en IS NOT NULL AS cancelado
              FROM pagos.recibo_oficial r JOIN pagos.pago p USING (pago_id) JOIN pagos.orden_pago o USING (orden_pago_id)
             WHERE o.tramite_id = @id AND (@folioRecibo IS NULL OR r.folio = @folioRecibo)
             ORDER BY r.emitido_en DESC, r.recibo_id DESC LIMIT 1
            """,
            new { id = tramite.Valor, folioRecibo },
            ct)));

    internal sealed record FilaReciboDelTramite(string Folio, DateTime EmitidoEn, bool Cancelado, string TipoRecibo, string PdfStorageKey);

    internal Task<IEnumerable<FilaReciboDelTramite>> RecibosDelTramite(TramiteId tramite, CancellationToken ct) =>
        Conexion.QueryAsync<FilaReciboDelTramite>(Cmd(
            """
            SELECT r.folio, r.emitido_en, r.cancelado_en IS NOT NULL AS cancelado, r.tipo_recibo, r.pdf_storage_key
              FROM pagos.recibo_oficial r JOIN pagos.pago p USING (pago_id) JOIN pagos.orden_pago o USING (orden_pago_id)
             WHERE o.tramite_id = @id ORDER BY r.emitido_en DESC, r.recibo_id DESC
            """,
            new { id = tramite.Valor }, ct));

    private sealed record FilaDatosRecibo(
        long TramiteId, string Folio, string Tipo, long? PredioId, string? Clave, string? Direccion, string Contribuyente,
        string? Curp, decimal Monto, string Metodo, string OpenpayId, string? Autorizacion, string OrderId, long OrdenPagoId,
        DateTime CompletadoEn);

    private sealed record FilaConceptoRecibo(string Descripcion, decimal Monto, string Clave,
        decimal? PredialImporteBase, decimal? PredialRecargos, decimal? PredialDescuentos, decimal? PredialAbonosAnteriores);

    /// <summary><c>null</c> si el pago no existe o no está completado.</summary>
    public async Task<DatosRecibo?> DatosRecibo(PagoId pago, CancellationToken ct = default)
    {
        var f = await Conexion.QuerySingleOrDefaultAsync<FilaDatosRecibo>(Cmd(
            """
            SELECT t.tramite_id, t.folio, t.tipo::text AS tipo, tp.predio_id, pf.clave_catastral::text AS clave,
                   concat_ws(' ', pf.calle_frente, pf.numero_postal) AS direccion,
                   coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS contribuyente,
                   pe.curp::text AS curp, pg.monto, pg.metodo::text AS metodo, pg.openpay_id, pg.autorizacion,
                   o.order_id, o.orden_pago_id, pg.completado_en
              FROM pagos.pago pg
              JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id)
              JOIN padron.persona pe ON pe.persona_id = t.titular_id
              LEFT JOIN LATERAL (SELECT predio_id FROM tramites.tramite_predio
                                  WHERE tramite_id = t.tramite_id ORDER BY predio_id LIMIT 1) tp ON true
              LEFT JOIN cartografia.v_predio_ficha pf ON pf.predio_id = tp.predio_id
             WHERE pg.pago_id = @id AND pg.estado = 'completed'
            """,
            new { id = pago.Valor },
            ct));
        if (f is null)
        {
            return null;
        }
        var conceptos = (await Conexion.QueryAsync<FilaConceptoRecibo>(Cmd(
            """
            SELECT c.descripcion, c.monto,
                   coalesce('TAR-' || upper(left(ta.tipo_tramite::text, 3)) || '-' || to_char(lower(ta.vigencia), 'YYYY'), 'PRE-' || h.ejercicio || '-' || h.periodo) AS clave,
                   c.predial_importe_base, c.predial_recargos, c.predial_descuentos, c.predial_abonos_anteriores
              FROM pagos.orden_pago_concepto c LEFT JOIN catalogo.tarifa ta USING (tarifa_id) LEFT JOIN padron.historial_predial h USING (historial_id)
             WHERE c.orden_pago_id = @orden ORDER BY c.renglon
            """,
            new { orden = f.OrdenPagoId },
            ct))).Select(c => new ConceptoRecibo(c.Descripcion, c.Clave, Dinero.Nuevo(c.Monto),
                LeerDesglosePredial(c.PredialImporteBase, c.PredialRecargos, c.PredialDescuentos, c.PredialAbonosAnteriores))).ToList();
        return new DatosRecibo
        {
            TramiteId = new TramiteId(f.TramiteId),
            TramiteFolio = f.Folio,
            TipoTramite = EnumBd.Parse<TipoTramite>(f.Tipo),
            PredioId = f.PredioId is { } p ? new PredioId(p) : null,
            Clave = f.Clave,
            Direccion = string.IsNullOrEmpty(f.Direccion) ? null : f.Direccion,
            Contribuyente = f.Contribuyente,
            Curp = f.Curp,
            Conceptos = conceptos,
            Total = Dinero.Nuevo(f.Monto),
            Metodo = EnumBd.Parse<MetodoPago>(f.Metodo),
            OpenpayId = f.OpenpayId,
            Autorizacion = f.Autorizacion,
            OrderId = f.OrderId,
            PagadoEn = Utc(f.CompletadoEn),
        };
    }

    /// <summary>Siguiente folio <c>REC-AAAA-nnnnnnn</c> (una secuencia: un reintento deja hueco).</summary>
    public async Task<string> ReservarFolioRecibo(CancellationToken ct = default) =>
        await Conexion.ExecuteScalarAsync<string>(Cmd(
            """
            SELECT 'REC-' || to_char(now() AT TIME ZONE 'America/Mexico_City', 'YYYY') || '-'
                   || lpad(nextval('pagos.folio_recibo_seq')::text, 7, '0')
            """,
            null,
            ct)) ?? throw new ErrorInfra("no se pudo reservar el folio del recibo");

    /// <summary><c>false</c> si ese pago ya tenía recibo (otra corrida ganó): no se inserta nada.</summary>
    public async Task<bool> GuardarRecibo(
        PagoId pago, TramiteId tramite, PredioId? predio, Guid uuid, string folio, string tipoRecibo, string pdfLlave, byte[] pdfSha256,
        CargaFirmada carga, byte[] firma, short llaveId, UsuarioId firmadoPor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(carga);
        // El pago bloqueado: dos corridas del mismo recibo se forman y la segunda ve la primera.
        await Conexion.ExecuteAsync(Cmd("SELECT pago_id FROM pagos.pago WHERE pago_id = @id FOR UPDATE", new { id = pago.Valor }, ct));
        if (await ReciboDePago(pago, ct) is not null
            || await Conexion.ExecuteScalarAsync<string>(Cmd("SELECT estado::text FROM pagos.pago WHERE pago_id = @id", new { id = pago.Valor }, ct)) != "completed")
        {
            return false;
        }
        var documento = await Conexion.ExecuteScalarAsync<long>(Cmd(
            """
            INSERT INTO tramites.documento_emitido
                (uuid_publico, tipo, folio, tramite_id, predio_id, pdf_storage_key, pdf_sha256, carga_firmada, firma, llave_id, firmado_por)
            VALUES (@uuid, 'recibo_oficial', @folio, @tramite, @predio, @pdfLlave, @pdfSha256, @carga::jsonb, @firma, @llaveId, @firmadoPor)
            RETURNING documento_emitido_id
            """,
            new
            {
                uuid,
                folio,
                tramite = tramite.Valor,
                predio = predio?.Valor,
                pdfLlave,
                pdfSha256,
                carga = carga.Json(),
                firma,
                llaveId,
                firmadoPor = firmadoPor.Valor,
            },
            ct));
        await Conexion.ExecuteAsync(Cmd(
            """
            INSERT INTO pagos.recibo_oficial
                (codigo_verificacion, folio, pago_id, tipo_recibo, firma_autoridad, pdf_storage_key, documento_emitido_id)
            VALUES (@uuid, @folio, @pago, @tipoRecibo, 'Dirección de Catastro (firma electrónica Ed25519)', @pdfLlave, @documento)
            """,
            new { uuid, folio, pago = pago.Valor, tipoRecibo, pdfLlave, documento },
            ct));
        // RF-PAG-09: el folio del recibo es el dato con que el dueño vincula su predio.
        await Conexion.ExecuteAsync(Cmd(
            """
            UPDATE padron.historial_predial h SET folio_recibo = coalesce(h.folio_recibo, @folio)
              FROM pagos.pago p JOIN pagos.orden_pago_concepto c USING (orden_pago_id)
              JOIN pagos.orden_pago o USING (orden_pago_id) JOIN tramites.tramite t USING (tramite_id)
              JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
             WHERE p.pago_id = @pago AND c.historial_id = h.historial_id
               -- Solo si pagó el dueño: el recibo de otro no prueba nada.
               AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                            WHERE pp.predio_id = h.predio_id AND pp.persona_id = u.persona_id AND upper_inf(pp.vigencia))
            """,
            new { folio, pago = pago.Valor },
            ct));
        return true;
    }
}
