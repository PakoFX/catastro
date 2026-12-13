-- RF-PAG-07 (#694): acota la re-consulta diaria de cargos completados a los últimos 90 días.
-- La ventana de 90 días es un criterio operativo de respaldo al webhook (no un plazo legal ni
-- garantía de detección de devoluciones posteriores); los webhooks siguen procesando cualquier
-- devolución sin límite de antigüedad.
CREATE OR REPLACE FUNCTION pagos.conciliacion_diaria(OUT expiradas int, OUT consultas int)
LANGUAGE plpgsql
SECURITY INVOKER AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('pagos.conciliacion_diaria'));
    UPDATE pagos.orden_pago SET estado = 'expirada'
     WHERE estado = 'pendiente' AND fecha_limite < now();
    GET DIAGNOSTICS expiradas = ROW_COUNT;

    -- Los cargos abiertos (in_progress, charge_pending) siempre se re-consultan.
    -- Los completados sin resolver solo se re-consultan si completado_en está dentro de los últimos 90 días.
    INSERT INTO auditoria.cola_trabajo (tipo, payload)
    SELECT 'consultar_cargo', jsonb_build_object('tipo', 'consultar_cargo', 'openpay_id', p.openpay_id)
      FROM pagos.pago p
     WHERE (p.estado IN ('in_progress', 'charge_pending')
            OR (p.estado = 'completed' AND p.resuelto_en IS NULL AND p.completado_en >= now() - interval '90 days'))
       AND NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo c
                        WHERE c.tipo = 'consultar_cargo' AND c.terminado_en IS NULL
                          AND c.payload->>'openpay_id' = p.openpay_id);
    GET DIAGNOSTICS consultas = ROW_COUNT;
END $$;
