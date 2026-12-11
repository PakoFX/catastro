-- #692 (RF-MOV-10, ERS §14.3): el alta de oficio (bien municipal, ejido o institución) espera en «pagado» mientras
-- el Gestor la traza; pasa a «por autorizar» cuando envía el trazo.

-- 1) El Director aprueba el documento que la acredita al autorizar el trazo. Solo en lo que se abrió de oficio.
CREATE POLICY documento_exento_director ON tramites.documento FOR UPDATE
    USING (seguridad.rol_actual() = 'DIR'
           AND EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = documento.tramite_id AND t.de_oficio));
CREATE POLICY documento_revision_exento ON tramites.documento_revision FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'DIR' AND revisado_por = seguridad.usuario_actual()
                AND EXISTS (SELECT 1 FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id)
                             WHERE d.documento_id = documento_revision.documento_id
                               AND t.de_oficio AND t.solicitante_id <> seguridad.usuario_actual()));

-- 2) Igual que en la 0101, pero lo de oficio no se reparte: en «pagado» ya lo lleva el Gestor que lo abrió.
CREATE OR REPLACE FUNCTION tramites.repartir_casos() RETURNS int
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    c record;
    g bigint;
    n int := 0;
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> '' THEN
        RAISE EXCEPTION 'solo el sistema reparte casos' USING ERRCODE = 'P0020';
    END IF;
    FOR c IN
        SELECT t.tramite_id, t.solicitante_id
          FROM tramites.tramite t
         WHERE t.asignado_a IS NULL AND NOT t.de_oficio AND t.estado IN ('en_revision', 'pagado')
           AND tramites.un_dia_habil_despues(tramites.espera_desde(t.tramite_id)) <= now()
         ORDER BY tramites.espera_desde(t.tramite_id), t.tramite_id
           FOR UPDATE OF t SKIP LOCKED
    LOOP
        SELECT u.usuario_id INTO g
          FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
         WHERE r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id <> c.solicitante_id
           AND tramites.atiende_casos(u.usuario_id)
         ORDER BY tramites.casos_abiertos(u.usuario_id),
                  (SELECT max(m.creado_en) FROM tramites.caso_movimiento m WHERE m.a = u.usuario_id) NULLS FIRST,
                  u.usuario_id
         LIMIT 1;
        CONTINUE WHEN g IS NULL;
        UPDATE tramites.tramite SET asignado_a = g, asignado_en = now() WHERE tramite_id = c.tramite_id;
        INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, motivo)
        VALUES (c.tramite_id, 'reparto', g, 'Nadie lo tomó en un día hábil');
        n := n + 1;
    END LOOP;
    -- Cada corrida agenda la siguiente, a la hora.
    INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
    SELECT 'repartir_casos', '{"tipo": "repartir_casos"}', now() + interval '1 hour'
     WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                        WHERE tipo = 'repartir_casos' AND terminado_en IS NULL AND ejecutar_en > now());
    RETURN n;
END $$;

-- 3) Las que quedaron «por autorizar» sin trazo enviado vuelven a «pagado».
WITH atorada AS (
    UPDATE tramites.tramite t SET estado = 'pagado', version = version + 1
     WHERE t.de_oficio AND t.estado = 'por_autorizar'
       AND EXISTS (SELECT 1 FROM tramites.orden_trabajo o WHERE o.tramite_id = t.tramite_id AND o.estado IN ('abierta', 'en_trazo'))
    RETURNING t.tramite_id)
INSERT INTO tramites.tramite_evento (tramite_id, de_estado, a_estado, motivo)
SELECT tramite_id, 'por_autorizar', 'pagado', 'Corrección: aún falta enviar el trazo al Director' FROM atorada;
