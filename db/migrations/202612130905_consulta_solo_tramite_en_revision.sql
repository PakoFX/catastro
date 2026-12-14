-- #956: «Hablar con un Gestor» solo sobre un trámite propio que ya está en revisión (de en_revision en adelante, sin
-- terminar). Ya no se abren consultas generales; las que existen se siguen leyendo, contestando y cerrando como antes.
-- Resultado: ok, prohibido, identidad, general (no trae folio), tramite (no es suyo o no existe), revision (todavía
-- en recibido), terminado (el trámite ya terminó) o abierta (ya tiene una abierta: se devuelve su id).
CREATE OR REPLACE FUNCTION tramites.abrir_consulta(p_folio text, p_texto text)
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
    IF p_folio IS NULL THEN
        RETURN QUERY SELECT 'general', NULL::bigint; RETURN;
    END IF;
    -- Una a la vez por cuenta: dos envíos simultáneos no abren dos.
    PERFORM pg_advisory_xact_lock(hashtext('tramites.consulta'), yo::int);
    SELECT x.tramite_id, x.estado::text, x.asignado_a INTO v_tramite, v_estado, v_asignado
      FROM tramites.tramite x WHERE x.folio = p_folio AND x.solicitante_id = yo;
    IF NOT FOUND THEN
        RETURN QUERY SELECT 'tramite', NULL::bigint; RETURN;
    END IF;
    IF v_estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN QUERY SELECT 'terminado', NULL::bigint; RETURN;
    END IF;
    IF v_estado = 'recibido' THEN
        RETURN QUERY SELECT 'revision', NULL::bigint; RETURN;
    END IF;
    SELECT c.consulta_id INTO nueva FROM tramites.consulta c WHERE c.tramite_id = v_tramite AND c.estado = 'abierta';
    IF nueva IS NOT NULL THEN
        RETURN QUERY SELECT 'abierta', nueva; RETURN;
    END IF;
    -- Con Gestor en el caso, la consulta va con él (consulta_gestor); sin él, se reparte como antes.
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
