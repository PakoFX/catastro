-- #1049 (RF-DOC-05, ADR-0008): rechazar un documento ya no pasa el trámite solo a «observaciones»; el Gestor las manda
-- juntas con «Enviar observaciones». Un Gestor que no lleva el caso podía mover el estado solo en la misma transacción en
-- que revisaba un documento (0045, 0115). Ahora también puede pasarlo de «en revisión» a «observaciones» si revisó algún
-- documento del trámite en esta ronda de revisión, es decir, desde su última entrada a «en revisión». Lo demás, igual
-- que en la 0115.
--
-- Si se revierte: se vuelve a crear la función de la 0115.
CREATE OR REPLACE FUNCTION tramites.fn_caso_de_otro() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF seguridad.rol_actual() = 'GES' AND NEW.estado IS DISTINCT FROM OLD.estado
       AND OLD.asignado_a IS NOT NULL AND OLD.asignado_a <> seguridad.usuario_actual()
       AND OLD.solicitante_id <> seguridad.usuario_actual()
       AND NOT (OLD.estado = 'pagado' AND NEW.estado = 'por_autorizar' AND EXISTS (
           SELECT 1 FROM tramites.orden_trabajo w
            WHERE w.tramite_id = NEW.tramite_id AND w.estado = 'en_trazo' AND w.editor_id = seguridad.usuario_actual()
       ))
       AND NOT (OLD.estado = 'en_revision' AND NEW.estado = 'observaciones' AND EXISTS (
           SELECT 1
             FROM tramites.documento_revision r
             JOIN tramites.documento d USING (documento_id)
            WHERE d.tramite_id = NEW.tramite_id
              AND r.revisado_por = seguridad.usuario_actual()
              AND r.creado_en >= (SELECT max(e.creado_en) FROM tramites.tramite_evento e
                                   WHERE e.tramite_id = NEW.tramite_id AND e.a_estado = 'en_revision')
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
