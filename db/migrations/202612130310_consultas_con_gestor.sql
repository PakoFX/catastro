-- #923 (RF-CAS-07): «Hablar con un Gestor». El ciudadano (o la persona moral) con la identidad probada escribe su duda
-- y la atiende una persona.
--
-- Dos entradas:
-- * Consulta de un trámite: la atiende el Gestor que lleva ese caso, sin reparto. Si el caso cambia de Gestor, la
--   consulta se va con él (quien atiende se calcula con `tramite.asignado_a`). Si el trámite todavía no tiene Gestor,
--   se reparte como una general hasta que lo tenga.
-- * Consulta general: se reparte en el momento al Gestor que menos consultas ha recibido en el mes. Sin Gestores
--   disponibles queda libre y la toma el primer Gestor que conteste.
--
-- Pocos mensajes: por turnos (el ciudadano no escribe dos veces seguidas) y como mucho 5 del ciudadano por consulta.
-- Una sola consulta abierta por trámite y una general a la vez. El Gestor la cierra con una nota opcional; también se
-- cierra sola cuando el trámite termina. Todo pasa por funciones SECURITY DEFINER que revisan las reglas; la app solo
-- lee con RLS. Cada fila queda en la bitácora.

CREATE TABLE tramites.consulta (
    consulta_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    solicitante_id bigint NOT NULL REFERENCES seguridad.usuario,
    tramite_id     bigint REFERENCES tramites.tramite,
    asignado_a     bigint REFERENCES seguridad.usuario,
    estado         text NOT NULL DEFAULT 'abierta' CHECK (estado IN ('abierta', 'cerrada')),
    creada_en      timestamptz NOT NULL DEFAULT now(),
    cerrada_en     timestamptz,
    cerrada_por    bigint REFERENCES seguridad.usuario,
    nota_cierre    text CHECK (char_length(nota_cierre) BETWEEN 1 AND 500),
    CONSTRAINT consulta_cierre_completo CHECK ((estado = 'abierta') = (cerrada_en IS NULL))
);
CREATE UNIQUE INDEX consulta_abierta_por_tramite_ux ON tramites.consulta (tramite_id)
    WHERE estado = 'abierta' AND tramite_id IS NOT NULL;
CREATE UNIQUE INDEX consulta_general_abierta_ux ON tramites.consulta (solicitante_id)
    WHERE estado = 'abierta' AND tramite_id IS NULL;
CREATE INDEX consulta_solicitante_ix ON tramites.consulta (solicitante_id, creada_en DESC);
CREATE INDEX consulta_asignado_ix ON tramites.consulta (asignado_a) WHERE estado = 'abierta';

CREATE TABLE tramites.consulta_mensaje (
    mensaje_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    consulta_id  bigint NOT NULL REFERENCES tramites.consulta,
    autor_id     bigint NOT NULL REFERENCES seguridad.usuario,
    del_personal boolean NOT NULL,
    texto        text NOT NULL CHECK (char_length(btrim(texto)) BETWEEN 2 AND 1000),
    -- Solo el Gestor manda un enlace, y solo a una pantalla del propio portal (p. ej. /tramites/cedula); tramos sin
    -- vacíos, porque «//otro» sería otro sitio para el navegador.
    enlace       text CHECK (char_length(enlace) <= 200 AND enlace ~ '^(/[A-Za-z0-9_-]+)+/?$'),
    creado_en    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT consulta_enlace_del_personal CHECK (enlace IS NULL OR del_personal)
);
CREATE INDEX consulta_mensaje_consulta_ix ON tramites.consulta_mensaje (consulta_id, mensaje_id);

CREATE TRIGGER aud_consulta AFTER INSERT OR UPDATE ON tramites.consulta
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('consulta_id');
CREATE TRIGGER aud_consulta_mensaje AFTER INSERT ON tramites.consulta_mensaje
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('mensaje_id');

-- Quién atiende la consulta: el Gestor del caso si lo tiene; si no, el que le tocó en el reparto (NULL = libre).
CREATE FUNCTION tramites.consulta_gestor(p_consulta bigint) RETURNS bigint
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT coalesce(t.asignado_a, c.asignado_a)
      FROM tramites.consulta c LEFT JOIN tramites.tramite t USING (tramite_id)
     WHERE c.consulta_id = p_consulta
$$;
REVOKE EXECUTE ON FUNCTION tramites.consulta_gestor(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.consulta_gestor(bigint) TO catastro_app;

-- RLS: el ciudadano ve las suyas; el Gestor, las que atiende y las libres; el Director y el Administrador, todas.
ALTER TABLE tramites.consulta ENABLE ROW LEVEL SECURITY;
CREATE POLICY consulta_ver ON tramites.consulta FOR SELECT USING (
    solicitante_id = seguridad.usuario_actual()
    OR seguridad.rol_actual() IN ('DIR', 'ADM')
    OR (seguridad.rol_actual() = 'GES'
        AND coalesce(tramites.consulta_gestor(consulta_id), seguridad.usuario_actual()) = seguridad.usuario_actual())
);
ALTER TABLE tramites.consulta_mensaje ENABLE ROW LEVEL SECURITY;
CREATE POLICY consulta_mensaje_ver ON tramites.consulta_mensaje FOR SELECT USING (
    EXISTS (SELECT 1 FROM tramites.consulta c WHERE c.consulta_id = consulta_mensaje.consulta_id)
);
GRANT SELECT ON tramites.consulta, tramites.consulta_mensaje TO catastro_app;

-- El Gestor activo que menos consultas ha recibido en el mes (en empate, el de menor id); NULL si no hay.
CREATE FUNCTION tramites.gestor_para_consulta(p_solicitante bigint) RETURNS bigint
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.usuario_id
      FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
     WHERE r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id <> p_solicitante
       AND tramites.atiende_casos(u.usuario_id)
     ORDER BY (SELECT count(*) FROM tramites.consulta c
                WHERE c.asignado_a = u.usuario_id
                  AND c.creada_en >= (date_trunc('month', now() AT TIME ZONE 'America/Mexico_City') AT TIME ZONE 'America/Mexico_City')),
              u.usuario_id
     LIMIT 1
$$;
REVOKE EXECUTE ON FUNCTION tramites.gestor_para_consulta(bigint) FROM PUBLIC;

-- Abre una consulta con su primer mensaje. Resultado: ok, prohibido, identidad, tramite (no es suyo o no existe),
-- terminado (el trámite ya terminó) o abierta (ya tiene una abierta: se devuelve su id).
CREATE FUNCTION tramites.abrir_consulta(p_folio text, p_texto text)
RETURNS TABLE (resultado text, consulta_id bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    yo bigint := seguridad.usuario_actual();
    v_tramite bigint;
    v_estado text;
    v_asignado bigint;
    g bigint;
    nueva bigint;
BEGIN
    IF seguridad.rol_actual() NOT IN ('CIU', 'MOR') OR yo IS NULL THEN
        RETURN QUERY SELECT 'prohibido', NULL::bigint; RETURN;
    END IF;
    IF NOT (SELECT u.identidad_probada FROM seguridad.usuario u WHERE u.usuario_id = yo) THEN
        RETURN QUERY SELECT 'identidad', NULL::bigint; RETURN;
    END IF;
    -- Una a la vez por cuenta: dos envíos simultáneos no abren dos.
    PERFORM pg_advisory_xact_lock(hashtext('tramites.consulta'), yo::int);
    IF p_folio IS NOT NULL THEN
        SELECT x.tramite_id, x.estado::text, x.asignado_a INTO v_tramite, v_estado, v_asignado
          FROM tramites.tramite x WHERE x.folio = p_folio AND x.solicitante_id = yo;
        IF NOT FOUND THEN
            RETURN QUERY SELECT 'tramite', NULL::bigint; RETURN;
        END IF;
        IF v_estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
            RETURN QUERY SELECT 'terminado', NULL::bigint; RETURN;
        END IF;
        SELECT c.consulta_id INTO nueva FROM tramites.consulta c WHERE c.tramite_id = v_tramite AND c.estado = 'abierta';
    ELSE
        SELECT c.consulta_id INTO nueva FROM tramites.consulta c
         WHERE c.solicitante_id = yo AND c.tramite_id IS NULL AND c.estado = 'abierta';
    END IF;
    IF nueva IS NOT NULL THEN
        RETURN QUERY SELECT 'abierta', nueva; RETURN;
    END IF;
    IF v_asignado IS NULL THEN
        g := tramites.gestor_para_consulta(yo);
    END IF;
    INSERT INTO tramites.consulta (solicitante_id, tramite_id, asignado_a)
    VALUES (yo, v_tramite, g)
    RETURNING tramites.consulta.consulta_id INTO nueva;
    INSERT INTO tramites.consulta_mensaje (consulta_id, autor_id, del_personal, texto)
    VALUES (nueva, yo, false, btrim(p_texto));
    RETURN QUERY SELECT 'ok', nueva;
END $$;
REVOKE EXECUTE ON FUNCTION tramites.abrir_consulta(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.abrir_consulta(text, text) TO catastro_app;

-- Un mensaje más. Resultado: ok, no_existe, cerrada, turno (el ciudadano espera la respuesta), tope (ya mandó 5),
-- prohibido (no es suya o la atiende otro Gestor).
-- El Gestor que contesta una consulta libre se queda con ella.
CREATE FUNCTION tramites.escribir_consulta(p_consulta bigint, p_texto text, p_enlace text)
RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    yo bigint := seguridad.usuario_actual();
    rol text := seguridad.rol_actual();
    c record;
    gestor bigint;
    ultimo boolean;
BEGIN
    SELECT x.consulta_id, x.solicitante_id, x.estado, x.tramite_id INTO c
      FROM tramites.consulta x WHERE x.consulta_id = p_consulta FOR UPDATE;
    IF NOT FOUND THEN
        RETURN 'no_existe';
    END IF;
    gestor := tramites.consulta_gestor(p_consulta);
    IF rol IN ('CIU', 'MOR') THEN
        IF c.solicitante_id <> yo THEN
            RETURN 'no_existe';
        END IF;
        IF c.estado = 'cerrada' THEN
            RETURN 'cerrada';
        END IF;
        SELECT m.del_personal INTO ultimo FROM tramites.consulta_mensaje m
         WHERE m.consulta_id = p_consulta ORDER BY m.mensaje_id DESC LIMIT 1;
        IF NOT coalesce(ultimo, true) THEN
            RETURN 'turno';
        END IF;
        IF (SELECT count(*) FROM tramites.consulta_mensaje m WHERE m.consulta_id = p_consulta AND NOT m.del_personal) >= 5 THEN
            RETURN 'tope';
        END IF;
        INSERT INTO tramites.consulta_mensaje (consulta_id, autor_id, del_personal, texto)
        VALUES (p_consulta, yo, false, btrim(p_texto));
        RETURN 'ok';
    END IF;
    IF rol <> 'GES' OR yo = c.solicitante_id THEN
        RETURN 'prohibido';
    END IF;
    IF gestor IS NOT NULL AND gestor <> yo THEN
        RETURN 'prohibido';
    END IF;
    IF c.estado = 'cerrada' THEN
        RETURN 'cerrada';
    END IF;
    IF gestor IS NULL THEN
        UPDATE tramites.consulta SET asignado_a = yo WHERE consulta_id = p_consulta;
    END IF;
    INSERT INTO tramites.consulta_mensaje (consulta_id, autor_id, del_personal, texto, enlace)
    VALUES (p_consulta, yo, true, btrim(p_texto), p_enlace);
    RETURN 'ok';
END $$;
REVOKE EXECUTE ON FUNCTION tramites.escribir_consulta(bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.escribir_consulta(bigint, text, text) TO catastro_app;

-- El Gestor que la atiende la cierra (con nota opcional). Resultado: ok, no_existe, cerrada o prohibido.
CREATE FUNCTION tramites.cerrar_consulta(p_consulta bigint, p_nota text)
RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    yo bigint := seguridad.usuario_actual();
    c record;
    gestor bigint;
BEGIN
    SELECT x.consulta_id, x.solicitante_id, x.estado INTO c
      FROM tramites.consulta x WHERE x.consulta_id = p_consulta FOR UPDATE;
    IF NOT FOUND OR (seguridad.rol_actual() IN ('CIU', 'MOR') AND c.solicitante_id <> yo) THEN
        RETURN 'no_existe';
    END IF;
    gestor := tramites.consulta_gestor(p_consulta);
    IF seguridad.rol_actual() <> 'GES' OR coalesce(gestor, yo) <> yo OR yo = c.solicitante_id THEN
        RETURN 'prohibido';
    END IF;
    IF c.estado = 'cerrada' THEN
        RETURN 'cerrada';
    END IF;
    UPDATE tramites.consulta
       SET estado = 'cerrada', cerrada_en = now(), cerrada_por = yo, nota_cierre = nullif(btrim(p_nota), ''),
           asignado_a = coalesce(asignado_a, yo)
     WHERE consulta_id = p_consulta;
    RETURN 'ok';
END $$;
REVOKE EXECUTE ON FUNCTION tramites.cerrar_consulta(bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.cerrar_consulta(bigint, text) TO catastro_app;

-- El correo de quien atiende la consulta (para avisarle) y el del ciudadano (para avisarle que le contestaron).
-- Solo a quien puede ver la consulta; NULL si no hay a quién avisar.
CREATE FUNCTION tramites.consulta_correos(p_consulta bigint)
RETURNS TABLE (gestor text, ciudadano text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT (SELECT g.correo::text FROM seguridad.usuario g
             WHERE g.usuario_id = tramites.consulta_gestor(c.consulta_id) AND g.estado = 'verificada'),
           (SELECT u.correo::text FROM seguridad.usuario u
             WHERE u.usuario_id = c.solicitante_id AND u.correo_verificado_en IS NOT NULL
               AND u.estado NOT IN ('baja', 'bloqueada'))
      FROM tramites.consulta c
     WHERE c.consulta_id = p_consulta
       AND (c.solicitante_id = seguridad.usuario_actual()
            OR tramites.consulta_gestor(c.consulta_id) = seguridad.usuario_actual())
$$;
REVOKE EXECUTE ON FUNCTION tramites.consulta_correos(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.consulta_correos(bigint) TO catastro_app;

-- La consulta de un trámite se cierra sola cuando el trámite termina.
CREATE FUNCTION tramites.fn_cerrar_consultas_del_tramite() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    UPDATE tramites.consulta
       SET estado = 'cerrada', cerrada_en = now(), nota_cierre = 'El trámite terminó.'
     WHERE tramite_id = NEW.tramite_id AND estado = 'abierta';
    RETURN NULL;
END $$;
CREATE TRIGGER cerrar_consultas_del_tramite AFTER UPDATE OF estado ON tramites.tramite
    FOR EACH ROW WHEN (NEW.estado::text IN ('emitido', 'rechazado', 'vencido', 'cancelado') AND OLD.estado IS DISTINCT FROM NEW.estado)
    EXECUTE FUNCTION tramites.fn_cerrar_consultas_del_tramite();
