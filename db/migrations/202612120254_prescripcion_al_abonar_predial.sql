-- #645 (RF-PAG-09): un bimestre puede prescribir entre la creación de la orden y el abono.
CREATE OR REPLACE FUNCTION padron.abonar_predial(p_orden bigint) RETURNS text LANGUAGE plpgsql AS $$
DECLARE
    v_esperados int;
    v_abonados  int;
    v_hoy       date;
BEGIN
    -- Sin un cargo confirmado por Openpay por el monto exacto de la orden no se abona nada.
    IF coalesce(seguridad.rol_actual(), '') <> '' OR NOT EXISTS (
        SELECT 1 FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
         WHERE o.orden_pago_id = p_orden AND p.estado = 'completed' AND p.monto = o.monto) THEN
        RETURN 'no hay un pago confirmado de esa orden';
    END IF;
    PERFORM 1 FROM padron.historial_predial h JOIN pagos.orden_pago_concepto c USING (historial_id)
      WHERE c.orden_pago_id = p_orden ORDER BY h.historial_id FOR UPDATE OF h;

    -- Toma el día local al aplicar el abono, incluso si se esperó un bloqueo durante el cambio de bimestre.
    v_hoy := catalogo.hoy(clock_timestamp());
    IF EXISTS (
        SELECT 1 FROM pagos.orden_pago_concepto c JOIN padron.historial_predial h USING (historial_id)
         WHERE c.orden_pago_id = p_orden AND padron.predial_prescrito(h.ejercicio, h.periodo, v_hoy)) THEN
        RETURN 'un bimestre de la orden ya prescribió; hay que devolver el pago';
    END IF;

    SELECT count(*) INTO v_esperados FROM pagos.orden_pago_concepto WHERE orden_pago_id = p_orden AND historial_id IS NOT NULL;
    SELECT count(*) INTO v_abonados FROM pagos.orden_pago_concepto c JOIN padron.historial_predial h USING (historial_id)
     WHERE c.orden_pago_id = p_orden AND h.saldo = c.monto;
    IF v_esperados = 0 OR v_abonados <> v_esperados THEN
        RETURN 'el predial de esos bimestres ya cambió; hay que devolver el pago';
    END IF;
    UPDATE padron.historial_predial h
       SET pagado = h.pagado + c.monto, fecha_pago = v_hoy
      FROM pagos.orden_pago_concepto c
     WHERE c.orden_pago_id = p_orden AND c.historial_id = h.historial_id;
    RETURN NULL;
END $$;
