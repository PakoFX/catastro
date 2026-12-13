-- #693: solo la operación completa puede registrar una devolución externa desde conciliación.
CREATE OR REPLACE FUNCTION pagos.fn_pago_solo_sistema() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> ''
       AND (NEW.estado, NEW.monto, NEW.openpay_id, NEW.orden_pago_id) IS DISTINCT FROM (OLD.estado, OLD.monto, OLD.openpay_id, OLD.orden_pago_id) THEN
        -- La función de registro corre como dueña; las operaciones directas de catastro_app quedan bloqueadas.
        IF current_user = (SELECT pg_catalog.pg_get_userbyid(relowner) FROM pg_catalog.pg_class WHERE oid = TG_RELID)
           AND seguridad.rol_actual() = 'DIR'
           AND OLD.estado = 'completed' AND NEW.estado = 'refunded'
           AND OLD.metodo IN ('bank_account', 'store')
           AND OLD.devolucion_pedida_en IS NOT NULL
           AND OLD.propuesta_por <> seguridad.usuario_actual()
           AND OLD.resuelto_en IS NULL AND NEW.resuelto_en IS NOT NULL
           AND NEW.resuelto_por = seguridad.usuario_actual() AND NEW.nota_resolucion IS NOT NULL
           AND (to_jsonb(NEW) - ARRAY['estado', 'resuelto_en', 'resuelto_por', 'nota_resolucion'])
               = (to_jsonb(OLD) - ARRAY['estado', 'resuelto_en', 'resuelto_por', 'nota_resolucion']) THEN
            RETURN NEW;
        END IF;
        RAISE EXCEPTION 'un pago solo lo confirma Openpay o el registro autorizado de devolución' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;

CREATE FUNCTION pagos.registrar_devolucion_manual(p_pago bigint, p_nota text) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $$
DECLARE
    v_actor bigint := seguridad.usuario_actual();
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' OR NOT EXISTS (
        SELECT 1 FROM seguridad.usuario u
          JOIN seguridad.rol r USING (rol_id)
          JOIN seguridad.rol_permiso rp USING (rol_id)
         WHERE u.usuario_id = v_actor AND r.clave = 'DIR' AND rp.permiso = 'pago:resolver:todos'
    ) THEN
        RAISE EXCEPTION 'se requiere un Director con permiso para resolver pagos' USING ERRCODE = 'P0020';
    END IF;
    IF p_nota IS NULL OR char_length(btrim(p_nota)) < 5 THEN
        RAISE EXCEPTION 'se requiere una nota de resolución' USING ERRCODE = '22023';
    END IF;

    UPDATE pagos.pago
       SET estado = 'refunded', resuelto_en = now(), resuelto_por = v_actor,
           nota_resolucion = propuesta || ' · ' || btrim(p_nota)
     WHERE pago_id = p_pago AND estado = 'completed' AND metodo IN ('bank_account', 'store')
       AND devolucion_pedida_en IS NOT NULL AND resuelto_en IS NULL
       AND propuesta IS NOT NULL AND propuesta_por <> v_actor;
    IF NOT FOUND THEN
        RETURN false;
    END IF;

    WITH r AS (
        UPDATE pagos.recibo_oficial AS r
           SET cancelado_en = now(),
               cancelado_por = CASE WHEN r.cancelacion_pedida_por IS DISTINCT FROM v_actor THEN v_actor END,
               motivo_cancelacion = 'Pago devuelto: ' || p.devolucion_motivo
          FROM pagos.pago p
         WHERE p.pago_id = p_pago AND p.pago_id = r.pago_id AND r.cancelado_en IS NULL
         RETURNING r.documento_emitido_id, r.motivo_cancelacion
    )
    UPDATE tramites.documento_emitido d
       SET estado = 'cancelado', cancelado_en = now(), motivo_cancelacion = r.motivo_cancelacion
      FROM r WHERE d.documento_emitido_id = r.documento_emitido_id AND d.estado = 'vigente';

    INSERT INTO auditoria.cola_trabajo (tipo, payload)
    VALUES ('avisar_devolucion', jsonb_build_object('tipo', 'avisar_devolucion', 'pago_id', p_pago));
    RETURN true;
END $$;

REVOKE ALL ON FUNCTION pagos.registrar_devolucion_manual(bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pagos.registrar_devolucion_manual(bigint, text) TO catastro_app;
