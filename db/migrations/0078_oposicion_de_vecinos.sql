-- EVE-9 (RF-MOV-02): la oposición al cambio de propietario es vecinal. Además del dueño vigente del predio, se puede
-- oponer el dueño vigente de un predio colindante (a 1 m o menos, para tolerar trazos que no comparten el borde exacto).
-- Un tercero sin predio al lado no se opone ni ve el aviso. El plazo y una sola oposición por trámite no cambian.

CREATE FUNCTION tramites.puede_oponerse(p_predio bigint, p_persona bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p_persona IS NOT NULL AND (
        EXISTS (SELECT 1 FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p_predio AND pp.persona_id = p_persona AND upper_inf(pp.vigencia))
     OR EXISTS (SELECT 1 FROM cartografia.predio p
                  JOIN cartografia.predio v ON v.predio_id <> p.predio_id AND v.estado <> 'baja'
                       AND ST_DWithin(ST_Transform(v.geom, 32615), ST_Transform(p.geom, 32615), 1)
                  JOIN padron.propietario_predio pp ON pp.predio_id = v.predio_id AND pp.persona_id = p_persona AND upper_inf(pp.vigencia)
                 WHERE p.predio_id = p_predio AND p.geom IS NOT NULL))
$$;
REVOKE EXECUTE ON FUNCTION tramites.puede_oponerse(bigint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.puede_oponerse(bigint, bigint) TO catastro_app;

-- Mismo cuerpo que en 0076; solo cambia quién: el dueño del predio o el de uno colindante.
CREATE OR REPLACE FUNCTION tramites.oposiciones_pendientes()
RETURNS TABLE (folio text, clave text, comprador text, plazo date, opuesta boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.folio, p.clave_catastral::text,
           concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social),
           o.plazo, o.opuesta_en IS NOT NULL
      FROM tramites.oposicion o
      JOIN tramites.tramite t USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN padron.persona pe ON pe.persona_id = t.titular_id
     WHERE (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND o.a_favor IS NULL
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
     ORDER BY o.plazo
$$;

CREATE OR REPLACE FUNCTION tramites.oponerse(p_folio text, p_motivo text)
RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
    v_opuesta timestamptz;
BEGIN
    SELECT t.tramite_id, tp.predio_id, o.plazo, o.opuesta_en
      INTO v_tramite, v_predio, v_plazo, v_opuesta
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario'
       AND (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF v_opuesta IS NOT NULL THEN
        RETURN 'Ya hay una oposición registrada';
    ELSIF v_plazo < current_date THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    UPDATE tramites.oposicion
       SET persona_id = seguridad.persona_actual(), motivo = p_motivo, opuesta_en = now()
     WHERE tramite_id = v_tramite;
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION tramites.oponerse_en_ventanilla(p_folio text, p_identificador text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
    v_opuesta timestamptz;
    v_titular bigint;
    v_persona bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT t.tramite_id, tp.predio_id, o.plazo, o.opuesta_en, t.titular_id INTO v_tramite, v_predio, v_plazo, v_opuesta, v_titular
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
        RETURN 'Esa persona no es dueña vigente del predio ni de uno colindante';
    ELSIF v_opuesta IS NOT NULL THEN
        RETURN 'Ya hay una oposición registrada';
    ELSIF v_plazo < current_date THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    UPDATE tramites.oposicion
       SET persona_id = v_persona, motivo = p_motivo, opuesta_en = now(), registrada_por = seguridad.usuario_actual()
     WHERE tramite_id = v_tramite;
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;
