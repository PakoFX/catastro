-- RF-PAG-07: el listado y las consultas a Openpay corren fuera de la transacción.
CREATE OR REPLACE FUNCTION pagos.conciliacion_diaria(OUT expiradas int, OUT consultas int)
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('pagos.conciliacion_diaria'));
    UPDATE pagos.orden_pago SET estado = 'expirada'
     WHERE estado = 'pendiente' AND fecha_limite < now();
    GET DIAGNOSTICS expiradas = ROW_COUNT;

    -- creation filtra el alta del cargo. La consulta individual detecta devoluciones posteriores
    -- incluso si el cargo quedó fuera del intervalo o el listado no incluye el objeto refund.
    INSERT INTO auditoria.cola_trabajo (tipo, payload)
    SELECT 'consultar_cargo', jsonb_build_object('tipo', 'consultar_cargo', 'openpay_id', p.openpay_id)
      FROM pagos.pago p
     WHERE (p.estado IN ('in_progress', 'charge_pending') OR (p.estado = 'completed' AND p.resuelto_en IS NULL))
       AND NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo c
                        WHERE c.tipo = 'consultar_cargo' AND c.terminado_en IS NULL
                          AND c.payload->>'openpay_id' = p.openpay_id);
    GET DIAGNOSTICS consultas = ROW_COUNT;
END $$;

CREATE OR REPLACE VIEW pagos.v_discrepancia WITH (security_invoker = true) AS
SELECT *
  FROM (SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text AS metodo, p.monto,
               o.monto AS monto_orden, p.completado_en,
               CASE
                   WHEN p.devolucion_pedida_en IS NOT NULL THEN 'Se rechazó sin hacer el plano: devolver'
                   WHEN p.monto <> o.monto THEN 'El monto cobrado no coincide con la orden'
                   WHEN o.estado <> 'pagada' THEN 'Cobro sobre una orden ' || o.estado::text
                   WHEN count(*) FILTER (WHERE p.monto = o.monto) OVER (
                       PARTITION BY o.orden_pago_id ORDER BY p.completado_en, p.pago_id) > 1
                       THEN 'Cobro duplicado: la orden ya estaba pagada; devolver en Openpay'
                   WHEN t.estado = 'por_pagar' THEN 'Orden pagada pero el trámite no avanzó'
               END AS motivo,
               p.propuesta, p.propuesta_por
          FROM pagos.pago p
          JOIN pagos.orden_pago o USING (orden_pago_id)
          JOIN tramites.tramite t USING (tramite_id)
         WHERE p.estado = 'completed' AND p.resuelto_en IS NULL) d
 WHERE motivo IS NOT NULL
UNION ALL
SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text, p.monto,
       o.monto, p.completado_en, 'Cargo devuelto en Openpay', p.propuesta, p.propuesta_por
  FROM pagos.pago p
  JOIN pagos.orden_pago o USING (orden_pago_id)
  JOIN tramites.tramite t USING (tramite_id)
 WHERE p.estado = 'refunded' AND p.resuelto_en IS NULL AND p.devolucion_pedida_en IS NULL;
