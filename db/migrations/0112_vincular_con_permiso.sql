-- #638 (RF-VIN-01, RF-MOR-03; decisión de Evelyn, 11 dic 2026): con la CURP o el RFC de otra persona y el folio de su
-- recibo ya no se liga su predio de inmediato. Se le pide permiso al dueño, igual que al seguir un predio ajeno, y
-- mientras no acepte no se muestra nada. Los vínculos que ya existían se quedan como están.

ALTER TABLE padron.seguimiento
    ADD COLUMN propietario_id bigint REFERENCES padron.persona,   -- el dueño cuyos datos escribió quien lo pide
    ADD COLUMN medio text CHECK (medio IN ('curp', 'rfc')),
    ADD CONSTRAINT vinculo_completo CHECK ((medio IS NULL) = (propietario_id IS NULL));
COMMENT ON COLUMN padron.seguimiento.medio IS 'NULL: seguimiento de una persona moral (RF-MOR-03). Con valor: permiso para vincular el predio.';

-- La cuenta es de esa persona: es la misma, o ya probó su identidad y su CURP o RFC coinciden.
CREATE FUNCTION padron.es_mi_persona(p_persona bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1 FROM seguridad.usuario u
                     JOIN padron.persona yo ON yo.persona_id = u.persona_id
                     JOIN padron.persona d ON d.persona_id = p_persona
                    WHERE u.usuario_id = seguridad.usuario_actual()
                      AND (yo.persona_id = d.persona_id
                           OR u.identidad_probada AND (d.curp = coalesce(yo.curp, yo.curp_declarada) OR d.rfc = coalesce(yo.rfc, yo.rfc_declarado))))
$$;

-- Pide el permiso. Vuelve a comprobar los datos, así que no se puede pedir sin conocerlos. Regresa el predio si la
-- solicitud es nueva (hay que avisar al dueño), NULL si ya estaba pedida, y `motivo` si no se puede.
CREATE FUNCTION padron.pedir_vinculo(p_curp text, p_rfc text, p_folio text)
RETURNS TABLE (nuevo_predio bigint, motivo_no text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    c record;
    v_usuario bigint := seguridad.usuario_actual();
BEGIN
    IF coalesce(seguridad.rol_actual(), '') NOT IN ('CIU', 'MOR') OR v_usuario IS NULL THEN
        RETURN QUERY SELECT NULL::bigint, 'Solo un ciudadano o una persona moral vincula predios'; RETURN;
    END IF;
    SELECT * INTO c FROM padron.predio_para_vincular(p_curp, p_rfc, p_folio);
    IF NOT FOUND THEN
        RETURN QUERY SELECT NULL::bigint, 'Los datos no coinciden con ningún predio'; RETURN;
    END IF;
    PERFORM padron.retirar_seguimientos_de_exduenos(c.predio_id);
    IF EXISTS (SELECT 1 FROM padron.seguimiento s
                WHERE s.usuario_id = v_usuario AND s.predio_id = c.predio_id AND s.estado IN ('pendiente', 'aceptado')) THEN
        RETURN QUERY SELECT NULL::bigint, NULL::text; RETURN;
    END IF;
    -- Que no le lleguen al dueño avisos sin fin de quien ya rechazó.
    IF EXISTS (SELECT 1 FROM padron.seguimiento s
                WHERE s.usuario_id = v_usuario AND s.predio_id = c.predio_id AND s.estado = 'rechazado'
                  AND s.decidido_en > now() - interval '30 days') THEN
        RETURN QUERY SELECT NULL::bigint, 'El dueño no aceptó; puedes volver a pedirlo 30 días después de su respuesta'; RETURN;
    END IF;
    IF (SELECT count(*) FROM padron.seguimiento s WHERE s.usuario_id = v_usuario AND s.creado_en > now() - interval '1 day') >= 20 THEN
        RETURN QUERY SELECT NULL::bigint, 'Llegaste al límite de 20 solicitudes por día'; RETURN;
    END IF;
    INSERT INTO padron.seguimiento (usuario_id, clave, predio_id, motivo, propietario_id, medio)
    SELECT v_usuario, p.clave_catastral::text, p.predio_id, 'Quiere vincularlo: conoce ' || CASE c.medio WHEN 'curp' THEN 'la CURP' ELSE 'el RFC' END
           || ' del dueño y el folio del último recibo', c.propietario_id, c.medio
      FROM cartografia.predio p WHERE p.predio_id = c.predio_id;
    RETURN QUERY SELECT c.predio_id::bigint, NULL::text;
END $$;

-- A quién se le avisa: los dueños vigentes que pueden decidir desde su cuenta.
CREATE FUNCTION padron.correos_de_duenos(p_predio bigint) RETURNS TABLE (correo text, clave text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.correo::text, p.clave_catastral::text
      FROM cartografia.predio p
      JOIN padron.propietario_predio pp ON pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
      JOIN seguridad.usuario u ON u.persona_id = pp.persona_id
     WHERE p.predio_id = p_predio AND u.identidad_probada AND u.correo_verificado_en IS NOT NULL
       AND u.estado NOT IN ('bloqueada', 'baja')
     ORDER BY u.correo
$$;
REVOKE EXECUTE ON FUNCTION padron.es_mi_persona(bigint), padron.pedir_vinculo(text, text, text), padron.correos_de_duenos(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.es_mi_persona(bigint), padron.pedir_vinculo(text, text, text), padron.correos_de_duenos(bigint) TO catastro_app;

-- El dueño acepta: queda vinculado. Retira el permiso (o deja de ser dueño): se desvincula.
CREATE FUNCTION padron.fn_vinculo_con_permiso() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_persona bigint := (SELECT persona_id FROM seguridad.usuario WHERE usuario_id = NEW.usuario_id);
BEGIN
    IF NEW.estado = 'aceptado' THEN
        INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
        VALUES (v_persona, NEW.predio_id, NEW.propietario_id, NEW.medio) ON CONFLICT (persona_id, predio_id) DO NOTHING;
    ELSIF NEW.estado = 'retirado' THEN
        DELETE FROM padron.predio_vinculado WHERE persona_id = v_persona AND predio_id = NEW.predio_id;
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER vinculo_con_permiso AFTER UPDATE OF estado ON padron.seguimiento
    FOR EACH ROW WHEN (NEW.medio IS NOT NULL AND OLD.estado IS DISTINCT FROM NEW.estado)
    EXECUTE FUNCTION padron.fn_vinculo_con_permiso();
