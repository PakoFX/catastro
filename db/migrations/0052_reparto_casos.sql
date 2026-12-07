-- RF-CAS-04 a RF-CAS-06 (ADR-0010): reparto automático y reasignación de casos.
--
-- 1. `tramites.caso_movimiento`: quién tomó, soltó, recibió o reasignó cada caso, y por qué.
-- 2. `tramites.repartir_casos()` (la corre el worker como sistema cada hora): lo que nadie toma en un
--    día hábil va al Gestor activo con menos casos abiertos; en empate, al que lleva más sin recibir.
-- 3. `tramites.reasignar_caso()`: el Director pasa un caso a otro Gestor, con motivo.
-- 4. Si un Gestor deja de estar activo (bloqueo, baja o cambio de rol), sus casos vuelven al reparto.
--    Lo hace un disparador: el ADM no recibe ningún permiso de trámites (BPMN M2).

CREATE TABLE tramites.caso_movimiento (
    movimiento_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id    bigint NOT NULL REFERENCES tramites.tramite,
    tipo          text NOT NULL CHECK (tipo IN ('tomar', 'soltar', 'reparto', 'reasignar', 'liberar')),
    de            bigint REFERENCES seguridad.usuario,
    a             bigint REFERENCES seguridad.usuario,
    por           bigint REFERENCES seguridad.usuario,           -- NULL = el sistema
    motivo        text,
    creado_en     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT reasignar_con_motivo CHECK (tipo <> 'reasignar' OR length(trim(motivo)) >= 5)
);
CREATE INDEX caso_movimiento_tramite_ix ON tramites.caso_movimiento (tramite_id, creado_en);
CREATE INDEX caso_movimiento_a_ix ON tramites.caso_movimiento (a, creado_en);
ALTER TABLE tramites.caso_movimiento ENABLE ROW LEVEL SECURITY;
CREATE POLICY caso_movimiento_ver ON tramites.caso_movimiento FOR SELECT
    USING (seguridad.rol_actual() IN ('GES', 'DIR'));
GRANT SELECT ON tramites.caso_movimiento TO catastro_app;
CREATE TRIGGER aud_caso_movimiento AFTER INSERT ON tramites.caso_movimiento
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('movimiento_id');

-- Permiso del Director para reasignar. El ADM nunca toca casos (M2) y el Gestor no reasigna.
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('caso:reasignar:todos', 'Pasar un caso de un Gestor a otro, con motivo');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'caso:reasignar:todos' FROM seguridad.rol WHERE clave = 'DIR';

CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo|cobro|identidad|valor|caso):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|valor:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver|caso:reasignar):'
        WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|valor:proponer|movimiento:abrir|predio:trazar|ot:abrir|cedula:editar):'
        ELSE false END
$$;

-- El mismo momento un día hábil después (sin sábados, domingos ni días inhábiles), en hora de Coatzacoalcos.
CREATE FUNCTION tramites.un_dia_habil_despues(p_desde timestamptz) RETURNS timestamptz
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    SELECT p_desde + (min(g.d)::date - (p_desde AT TIME ZONE 'America/Mexico_City')::date) * interval '1 day'
      FROM generate_series((p_desde AT TIME ZONE 'America/Mexico_City')::date + 1,
                           (p_desde AT TIME ZONE 'America/Mexico_City')::date + 30, interval '1 day') AS g(d)
     WHERE extract(isodow FROM g.d) < 6
       AND NOT EXISTS (SELECT 1 FROM catalogo.dia_inhabil i WHERE i.fecha = g.d::date)
$$;

-- Casos abiertos de cada Gestor: lo que pesa en el reparto.
CREATE FUNCTION tramites.casos_abiertos(p_gestor bigint) RETURNS int
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    SELECT count(*)::int FROM tramites.tramite
     WHERE asignado_a = p_gestor AND estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
$$;

-- Desde cuándo espera un caso sin Gestor: lo último que le pasó, o cuando lo soltaron.
-- Lo que se liberó porque su Gestor dejó de estar activo no vuelve a esperar.
CREATE FUNCTION tramites.espera_desde(p_tramite bigint) RETURNS timestamptz
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    SELECT greatest((SELECT max(e.creado_en) FROM tramites.tramite_evento e WHERE e.tramite_id = p_tramite),
                    (SELECT max(m.creado_en) FROM tramites.caso_movimiento m WHERE m.tramite_id = p_tramite AND m.tipo = 'soltar'))
$$;

CREATE FUNCTION tramites.repartir_casos() RETURNS int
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
REVOKE ALL ON FUNCTION tramites.repartir_casos() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.repartir_casos() TO catastro_app;

-- El Director pasa el caso a otro Gestor. La API ya resolvió el trámite con su RLS.
-- Devuelve 'ok' o por qué no: 'prohibido', 'cerrado', 'gestor', 'propio' o 'mismo'.
CREATE FUNCTION tramites.reasignar_caso(p_tramite bigint, p_gestor bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    t record;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN 'prohibido';
    END IF;
    SELECT tramite_id, estado, asignado_a, solicitante_id INTO t FROM tramites.tramite WHERE tramite_id = p_tramite FOR UPDATE;
    IF t.tramite_id IS NULL OR t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN 'cerrado';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                    WHERE u.usuario_id = p_gestor AND r.base = 'GES' AND u.estado = 'verificada') THEN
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
REVOKE ALL ON FUNCTION tramites.reasignar_caso(bigint, bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.reasignar_caso(bigint, bigint, text) TO catastro_app;

-- Gestores activos y su carga, para que el Director elija a quién reasignar.
CREATE FUNCTION tramites.gestores_activos()
RETURNS TABLE (usuario_id bigint, nombre text, abiertos int)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.usuario_id,
           coalesce(nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), ''), u.correo::text),
           tramites.casos_abiertos(u.usuario_id)
      FROM seguridad.usuario u
      JOIN seguridad.rol r USING (rol_id)
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE r.base = 'GES' AND u.estado = 'verificada' AND seguridad.rol_actual() = 'DIR'
     ORDER BY 3, 2
$$;
REVOKE ALL ON FUNCTION tramites.gestores_activos() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.gestores_activos() TO catastro_app;

-- Un Gestor que deja de estar activo suelta sus casos abiertos: vuelven al reparto sin esperar otro día.
CREATE FUNCTION tramites.fn_liberar_casos() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    IF (SELECT base FROM seguridad.rol WHERE rol_id = OLD.rol_id) = 'GES' AND OLD.estado = 'verificada'
       AND (NEW.estado <> 'verificada' OR (SELECT base FROM seguridad.rol WHERE rol_id = NEW.rol_id) <> 'GES') THEN
        INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, por, motivo)
        SELECT tramite_id, 'liberar', OLD.usuario_id, seguridad.usuario_actual(), 'El Gestor ya no está activo'
          FROM tramites.tramite
         WHERE asignado_a = OLD.usuario_id AND estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado');
        UPDATE tramites.tramite SET asignado_a = NULL, asignado_en = NULL
         WHERE asignado_a = OLD.usuario_id AND estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado');
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER liberar_casos AFTER UPDATE OF estado, rol_id ON seguridad.usuario
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_liberar_casos();

-- Primera corrida; después cada una agenda la siguiente.
INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
VALUES ('repartir_casos', '{"tipo": "repartir_casos"}', now());
