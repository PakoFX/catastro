-- Se cuentan solo los cargos completados que coinciden con el monto de la orden y siguen sin resolver.
CREATE OR REPLACE VIEW pagos.v_discrepancia WITH (security_invoker = true) AS
SELECT *
  FROM (SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text AS metodo, p.monto,
               o.monto AS monto_orden, p.completado_en,
               CASE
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
 WHERE motivo IS NOT NULL;
