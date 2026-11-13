-- RF-PAG-07: conciliación diaria contra Openpay.
--
-- 1. `pagos.conciliacion_diaria()` (la corre el worker como sistema, rol ''):
--    expira órdenes vencidas, encola una re-consulta a Openpay por cada cargo abierto
--    y deja programada la siguiente corrida a las 03:00 de Coatzacoalcos.
-- 2. `pagos.v_discrepancia`: cobros completados que no cuadran (doble cobro, monto
--    distinto, orden no pendiente, trámite que no avanzó). Caja la revisa, devuelve en
--    el panel de Openpay si hace falta y la marca resuelta con una nota.

ALTER TABLE pagos.pago
    ADD COLUMN resuelto_en  timestamptz,
    ADD COLUMN resuelto_por bigint REFERENCES seguridad.usuario,
    ADD COLUMN nota_resolucion text,
    ADD CONSTRAINT resolucion_justificada
        CHECK (resuelto_en IS NULL OR (resuelto_por IS NOT NULL AND length(trim(nota_resolucion)) >= 5));

CREATE FUNCTION pagos.siguiente_conciliacion() RETURNS timestamptz LANGUAGE sql STABLE AS $$
    SELECT (date_trunc('day', now() AT TIME ZONE 'America/Mexico_City') + interval '1 day 3 hours')
           AT TIME ZONE 'America/Mexico_City'
$$;

CREATE FUNCTION pagos.conciliacion_diaria(OUT expiradas int, OUT consultas int)
LANGUAGE plpgsql AS $$
BEGIN
    UPDATE pagos.orden_pago SET estado = 'expirada'
     WHERE estado = 'pendiente' AND fecha_limite < now();
    GET DIAGNOSTICS expiradas = ROW_COUNT;

    -- ponytail: solo re-consulta lo abierto. Un listado de Openpay por fecha
    -- (GET /charges?creation[gte]=…) detectaría además devoluciones hechas en su panel.
    INSERT INTO auditoria.cola_trabajo (tipo, payload)
    SELECT 'consultar_cargo', jsonb_build_object('tipo', 'consultar_cargo', 'openpay_id', p.openpay_id)
      FROM pagos.pago p
     WHERE p.estado IN ('in_progress', 'charge_pending')
       AND NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo c
                        WHERE c.tipo = 'consultar_cargo' AND c.terminado_en IS NULL
                          AND c.payload->>'openpay_id' = p.openpay_id);
    GET DIAGNOSTICS consultas = ROW_COUNT;

    INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
    SELECT 'conciliar', '{"tipo": "conciliar"}', pagos.siguiente_conciliacion()
     WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                        WHERE tipo = 'conciliar' AND terminado_en IS NULL AND ejecutar_en > now());
END $$;

-- Primera corrida programada; después cada corrida agenda la siguiente.
INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
VALUES ('conciliar', '{"tipo": "conciliar"}', pagos.siguiente_conciliacion());

CREATE VIEW pagos.v_discrepancia WITH (security_invoker = true) AS
SELECT *
  FROM (SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text AS metodo, p.monto,
               o.monto AS monto_orden, p.completado_en,
               CASE
                   WHEN p.monto <> o.monto THEN 'El monto cobrado no coincide con la orden'
                   WHEN row_number() OVER (PARTITION BY o.orden_pago_id ORDER BY p.completado_en, p.pago_id) > 1
                       THEN 'Cobro duplicado: la orden ya estaba pagada; devolver en Openpay'
                   WHEN o.estado <> 'pagada' THEN 'Cobro sobre una orden ' || o.estado::text
                   WHEN t.estado = 'por_pagar' THEN 'Orden pagada pero el trámite no avanzó'
               END AS motivo
          FROM pagos.pago p
          JOIN pagos.orden_pago o USING (orden_pago_id)
          JOIN tramites.tramite t USING (tramite_id)
         WHERE p.estado = 'completed' AND p.resuelto_en IS NULL) d
 WHERE motivo IS NOT NULL;

GRANT SELECT ON pagos.v_discrepancia TO catastro_app;
