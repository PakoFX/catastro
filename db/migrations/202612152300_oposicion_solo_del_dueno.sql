-- #1064 (RF-MOV-02): al cambio de propietario ya solo se opone el dueño vigente del predio. El de un predio colindante
-- (0078) deja de ver el aviso, de recibir el correo y de poder oponerse, en la web y en ventanilla.
-- Las oposiciones que un vecino ya presentó no se borran: el Director las resuelve como cualquier otra.

CREATE OR REPLACE FUNCTION tramites.puede_oponerse(p_predio bigint, p_persona bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p_persona IS NOT NULL AND EXISTS (
        SELECT 1 FROM padron.propietario_predio pp
         WHERE pp.predio_id = p_predio AND pp.persona_id = p_persona AND upper_inf(pp.vigencia))
$$;

-- Igual que en la 0108, sin la columna `vecino`: quien ve el aviso es dueño y siempre ve quién compra.
DROP FUNCTION tramites.oposiciones_pendientes();
CREATE FUNCTION tramites.oposiciones_pendientes()
RETURNS TABLE (folio text, clave text, comprador text, plazo date, opuesta boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.folio, p.clave_catastral::text,
           concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social),
           o.plazo, mia.oposicion_id IS NOT NULL
      FROM tramites.oposicion o
      JOIN tramites.tramite t USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN padron.persona pe ON pe.persona_id = t.titular_id
      LEFT JOIN tramites.oposicion_presentada mia ON mia.tramite_id = t.tramite_id AND mia.persona_id = seguridad.persona_actual()
     WHERE (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND mia.a_favor IS NULL
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
     ORDER BY o.plazo
$$;
REVOKE EXECUTE ON FUNCTION tramites.oposiciones_pendientes() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.oposiciones_pendientes() TO catastro_app;

-- Igual que en la 0081, sin la columna `vecino`.
DROP FUNCTION tramites.correos_aviso_oposicion(bigint);
CREATE FUNCTION tramites.correos_aviso_oposicion(p_tramite bigint)
RETURNS TABLE (correo text, clave text, plazo date)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.correo::text, p.clave_catastral::text, o.plazo
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN seguridad.usuario u ON u.correo_verificado_en IS NOT NULL AND u.estado NOT IN ('bloqueada', 'baja')
     WHERE t.tramite_id = p_tramite AND t.tipo = 'cambio_propietario'
       AND u.persona_id IS DISTINCT FROM t.titular_id AND u.usuario_id IS DISTINCT FROM t.solicitante_id
       AND tramites.puede_oponerse(p.predio_id, u.persona_id)
       AND (u.identidad_probada OR EXISTS (SELECT 1 FROM padron.predio_vinculado v WHERE v.persona_id = u.persona_id))
     ORDER BY u.correo
$$;
REVOKE EXECUTE ON FUNCTION tramites.correos_aviso_oposicion(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.correos_aviso_oposicion(bigint) TO catastro_app;

-- Igual que en la 0108; solo cambia el mensaje, que mencionaba el predio colindante.
CREATE OR REPLACE FUNCTION tramites.oponerse_en_ventanilla(p_folio text, p_identificador text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
    v_titular bigint;
    v_persona bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT t.tramite_id, tp.predio_id, o.plazo, t.titular_id INTO v_tramite, v_predio, v_plazo, v_titular
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario' AND t.solicitante_id <> seguridad.usuario_actual()
       AND (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT pe.persona_id INTO v_persona
      FROM padron.persona pe
     WHERE (pe.curp = p_identificador OR pe.rfc = p_identificador)
       AND pe.persona_id IS DISTINCT FROM v_titular
       AND tramites.puede_oponerse(v_predio, pe.persona_id)
     LIMIT 1;
    IF v_persona IS NULL THEN
        RETURN 'Esa persona no es dueña vigente del predio';
    ELSIF EXISTS (SELECT 1 FROM tramites.oposicion_presentada WHERE tramite_id = v_tramite AND persona_id = v_persona) THEN
        RETURN 'Esa persona ya registró su oposición';
    ELSIF v_plazo < catalogo.hoy() THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    INSERT INTO tramites.oposicion_presentada (tramite_id, persona_id, motivo, registrada_por)
    VALUES (v_tramite, v_persona, p_motivo, seguridad.usuario_actual());
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;
