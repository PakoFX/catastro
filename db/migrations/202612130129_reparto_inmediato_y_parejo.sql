-- #917 (RF-CAS-05): ningún caso se queda sin Gestor y el reparto es parejo.
--
-- 1) El caso se reparte en cuanto llega a «en revisión» o «pagado» (antes esperaba un día hábil a que alguien lo
--    tomara): un disparador encola una corrida inmediata de `repartir_casos`.
-- 2) Gana el Gestor que MENOS CASOS HA RECIBIDO en el mes (repartos, tomas y reasignaciones; el mismo trámite
--    cuenta una vez), no el que menos tiene abiertos: así no se castiga al que termina rápido. En empate, el que
--    lleva más tiempo sin recibir uno.
-- 3) A quien acaba de soltar o devolver el caso no se le regresa.
-- Lo de oficio sigue fuera: lo lleva el Gestor que lo abrió (0105).

CREATE FUNCTION tramites.casos_recibidos_mes(p_gestor bigint) RETURNS int
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT count(DISTINCT m.tramite_id)::int
      FROM tramites.caso_movimiento m
     WHERE m.a = p_gestor AND m.tipo IN ('tomar', 'reparto', 'reasignar')
       AND m.creado_en >= (date_trunc('month', now() AT TIME ZONE 'America/Mexico_City') AT TIME ZONE 'America/Mexico_City')
$$;
REVOKE EXECUTE ON FUNCTION tramites.casos_recibidos_mes(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.casos_recibidos_mes(bigint) TO catastro_app;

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
        SELECT t.tramite_id, t.solicitante_id,
               (SELECT m.de FROM tramites.caso_movimiento m
                 WHERE m.tramite_id = t.tramite_id AND m.tipo IN ('soltar', 'liberar', 'devolver')
                 ORDER BY m.creado_en DESC, m.movimiento_id DESC LIMIT 1) AS lo_dejo
          FROM tramites.tramite t
         WHERE t.asignado_a IS NULL AND NOT t.de_oficio AND t.estado IN ('en_revision', 'pagado')
         ORDER BY tramites.espera_desde(t.tramite_id), t.tramite_id
           FOR UPDATE OF t SKIP LOCKED
    LOOP
        SELECT u.usuario_id INTO g
          FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
         WHERE r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id <> c.solicitante_id
           AND u.usuario_id IS DISTINCT FROM c.lo_dejo
           AND tramites.atiende_casos(u.usuario_id)
         ORDER BY tramites.casos_recibidos_mes(u.usuario_id),
                  (SELECT max(m.creado_en) FROM tramites.caso_movimiento m WHERE m.a = u.usuario_id) NULLS FIRST,
                  u.usuario_id
         LIMIT 1;
        -- Si el único disponible es quien lo dejó, se le regresa antes que dejarlo sin Gestor.
        IF g IS NULL AND c.lo_dejo IS NOT NULL THEN
            SELECT u.usuario_id INTO g
              FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
             WHERE u.usuario_id = c.lo_dejo AND r.base = 'GES' AND u.estado = 'verificada'
               AND u.usuario_id <> c.solicitante_id AND tramites.atiende_casos(u.usuario_id);
        END IF;
        -- Sin Gestores disponibles queda libre; el worker avisa al Director y al Administrador y reintenta.
        CONTINUE WHEN g IS NULL;
        UPDATE tramites.tramite SET asignado_a = g, asignado_en = now() WHERE tramite_id = c.tramite_id;
        INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, motivo)
        VALUES (c.tramite_id, 'reparto', g, 'Reparto automático al Gestor que menos casos ha recibido en el mes');
        n := n + 1;
    END LOOP;
    -- Cada corrida agenda la siguiente, a la hora.
    INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
    SELECT 'repartir_casos', '{"tipo": "repartir_casos"}', now() + interval '1 hour'
     WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                        WHERE tipo = 'repartir_casos' AND terminado_en IS NULL AND ejecutar_en > now() + interval '1 minute');
    RETURN n;
END $$;

-- Disparador: un caso libre que llega a «en revisión» o «pagado» pide una corrida inmediata (una sola en espera).
CREATE FUNCTION tramites.fn_pedir_reparto() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    IF NEW.asignado_a IS NULL AND NOT NEW.de_oficio AND NEW.estado IN ('en_revision', 'pagado') THEN
        PERFORM pg_advisory_xact_lock(hashtext('tramites.pedir_reparto'));
        INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
        SELECT 'repartir_casos', '{"tipo": "repartir_casos"}', now()
         WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                            WHERE tipo = 'repartir_casos' AND terminado_en IS NULL
                              AND ejecutar_en <= now() + interval '1 minute' AND intentos < max_intentos);
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER pedir_reparto AFTER INSERT OR UPDATE OF estado, asignado_a ON tramites.tramite
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_pedir_reparto();

-- La vista del Director: además de los abiertos, cuántos recibió cada Gestor en el mes.
DROP FUNCTION tramites.gestores_activos();
CREATE FUNCTION tramites.gestores_activos()
RETURNS TABLE (usuario_id bigint, nombre text, abiertos int, recibidos_mes int)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.usuario_id,
           coalesce(nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), ''), u.correo::text),
           tramites.casos_abiertos(u.usuario_id),
           tramites.casos_recibidos_mes(u.usuario_id)
      FROM seguridad.usuario u
      JOIN seguridad.rol r USING (rol_id)
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE r.base = 'GES' AND u.estado = 'verificada' AND tramites.atiende_casos(u.usuario_id)
       AND seguridad.rol_actual() IN ('DIR', 'ADM')
     ORDER BY 3, 2
$$;
REVOKE EXECUTE ON FUNCTION tramites.gestores_activos() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.gestores_activos() TO catastro_app;

-- Lo que hoy está libre se reparte en la siguiente corrida.
INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
SELECT 'repartir_casos', '{"tipo": "repartir_casos"}', now()
 WHERE EXISTS (SELECT 1 FROM tramites.tramite WHERE asignado_a IS NULL AND NOT de_oficio AND estado IN ('en_revision', 'pagado'));
