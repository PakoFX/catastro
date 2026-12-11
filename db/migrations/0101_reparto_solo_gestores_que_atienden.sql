-- #624: los casos solo van a quien puede atenderlos. Antes bastaba la base GES y la cuenta «verificada»:
-- - un Gestor recién dado de alta (sin haber elegido contraseña) recibía el siguiente caso del reparto, porque nunca
--   había recibido uno, y si su invitación vencía el caso se quedaba ahí;
-- - un rol personalizado con base GES sin `documento:revisar:todos` recibía casos por reasignación y luego no podía
--   ni soltarlos (403).
-- Ahora, además: que ya haya iniciado sesión alguna vez y que su rol tenga el permiso de revisar.
CREATE FUNCTION tramites.atiende_casos(p_usuario bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (
        SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
         WHERE u.usuario_id = p_usuario AND r.base = 'GES' AND u.estado = 'verificada'
           AND EXISTS (SELECT 1 FROM seguridad.rol_permiso rp WHERE rp.rol_id = u.rol_id AND rp.permiso = 'documento:revisar:todos')
           AND EXISTS (SELECT 1 FROM seguridad.sesion s WHERE s.usuario_id = u.usuario_id))
$$;
REVOKE ALL ON FUNCTION tramites.atiende_casos(bigint) FROM PUBLIC;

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
         WHERE t.asignado_a IS NULL AND t.estado IN ('en_revision', 'pagado')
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

CREATE OR REPLACE FUNCTION tramites.reasignar_caso(p_tramite bigint, p_gestor bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    t record;
BEGIN
    IF coalesce(seguridad.rol_actual(), '') NOT IN ('DIR', 'ADM') THEN
        RETURN 'prohibido';
    END IF;
    SELECT tramite_id, estado, asignado_a, solicitante_id INTO t FROM tramites.tramite WHERE tramite_id = p_tramite FOR UPDATE;
    IF t.tramite_id IS NULL OR t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN 'cerrado';
    END IF;
    IF NOT tramites.atiende_casos(p_gestor) THEN
        RETURN 'gestor';
    END IF;
    IF p_gestor = t.solicitante_id THEN
        RETURN 'propio';
    END IF;
    IF p_gestor = t.asignado_a THEN
        RETURN 'mismo';
    END IF;
    UPDATE tramites.tramite SET asignado_a = p_gestor, asignado_en = now() WHERE tramite_id = p_tramite;
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, a, por, motivo)
    VALUES (p_tramite, 'reasignar', t.asignado_a, p_gestor, seguridad.usuario_actual(), trim(p_motivo));
    RETURN 'ok';
END $$;

CREATE OR REPLACE FUNCTION tramites.gestores_activos()
RETURNS TABLE (usuario_id bigint, nombre text, abiertos int)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.usuario_id,
           coalesce(nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), ''), u.correo::text),
           tramites.casos_abiertos(u.usuario_id)
      FROM seguridad.usuario u
      JOIN seguridad.rol r USING (rol_id)
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE r.base = 'GES' AND u.estado = 'verificada' AND tramites.atiende_casos(u.usuario_id)
       AND seguridad.rol_actual() IN ('DIR', 'ADM')
     ORDER BY 3, 2
$$;
