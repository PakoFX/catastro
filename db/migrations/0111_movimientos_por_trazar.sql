-- #702 (ERS §14.3): el alta, la fusión y la subdivisión ya pagadas esperan en «pagado» mientras el Gestor visita y
-- traza; pasan a «por autorizar» cuando envía el trazo. Antes pasaban solas al pagarse: las que están así se corrigen.
-- Lo exento que no es de oficio sigue como estaba: no tiene pago.
WITH adelantado AS (
    UPDATE tramites.tramite t SET estado = 'pagado', version = version + 1
     WHERE t.tipo IN ('alta', 'fusion', 'subdivision') AND t.estado = 'por_autorizar'
       AND EXISTS (SELECT 1 FROM tramites.orden_trabajo o WHERE o.tramite_id = t.tramite_id AND o.estado IN ('abierta', 'en_trazo'))
       AND EXISTS (SELECT 1 FROM tramites.tramite_evento e WHERE e.tramite_id = t.tramite_id AND e.a_estado = 'pagado')
    RETURNING t.tramite_id)
INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, motivo)
SELECT tramite_id, 'por_autorizar', 'pagado', 'Corrección: aún falta enviar el trazo al Director' FROM adelantado;

-- En la fusión y la subdivisión puede trazar un Gestor que no lleva el caso: él envía su trazo, así que también mueve
-- el trámite de «pagado» a «por autorizar». Lo demás, igual que en la 0045.
CREATE OR REPLACE FUNCTION tramites.fn_caso_de_otro() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF seguridad.rol_actual() = 'GES' AND NEW.estado IS DISTINCT FROM OLD.estado
       AND OLD.asignado_a IS NOT NULL AND OLD.asignado_a <> seguridad.usuario_actual()
       AND OLD.solicitante_id <> seguridad.usuario_actual()
       AND NOT (OLD.estado = 'pagado' AND NEW.estado = 'por_autorizar' AND EXISTS (
           SELECT 1 FROM tramites.orden_trabajo w
            WHERE w.tramite_id = NEW.tramite_id AND w.estado = 'en_trazo' AND w.editor_id = seguridad.usuario_actual()
       ))
       AND NOT EXISTS (
           SELECT 1
             FROM tramites.documento_revision r
             JOIN tramites.documento d USING (documento_id)
            WHERE d.tramite_id = NEW.tramite_id
              AND r.revisado_por = seguridad.usuario_actual()
              AND r.creado_en = now()
       ) THEN
        RAISE EXCEPTION 'este caso lo lleva otro gestor' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
