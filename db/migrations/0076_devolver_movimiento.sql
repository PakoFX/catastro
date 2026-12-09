-- RF-CAS-04 (#236, MIG-3): el Director devuelve al Gestor una baja o un cambio de propietario para corregir.
-- La orden de trabajo queda «devuelta» (la misma orden; al reenviarse vuelve a «por autorizar»). El trámite
-- regresa con el Gestor (en_revision, o pagado si ya se pagó) y el Gestor pide al solicitante el documento que
-- haga falta. El valor nuevo del enum no se puede usar como enum en la misma transacción: por eso las funciones
-- comparan el texto (estado::text = 'devuelta').
ALTER TYPE catalogo.estado_ot ADD VALUE IF NOT EXISTS 'devuelta' AFTER 'por_autorizar';

-- El plazo de oposición sigue corriendo mientras la orden está devuelta: el dueño vigente se sigue pudiendo oponer.
-- Mismo cuerpo que en 0025 y 0040; solo cambia la condición del estado del trámite.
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
       AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = tp.predio_id AND upper_inf(pp.vigencia)
                      AND pp.persona_id = seguridad.persona_actual())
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
       AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = tp.predio_id AND upper_inf(pp.vigencia)
                      AND pp.persona_id = seguridad.persona_actual())
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF v_opuesta IS NOT NULL THEN
        RETURN 'Ya te opusiste a este cambio';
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
    v_persona bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT t.tramite_id, tp.predio_id, o.plazo, o.opuesta_en INTO v_tramite, v_predio, v_plazo, v_opuesta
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
      JOIN padron.propietario_predio pp ON pp.persona_id = pe.persona_id AND pp.predio_id = v_predio AND upper_inf(pp.vigencia)
     WHERE pe.curp = p_identificador OR pe.rfc = p_identificador LIMIT 1;
    IF v_persona IS NULL THEN
        RETURN 'Esa persona no es dueña vigente del predio';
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

-- Con la orden devuelta, el Gestor pide al solicitante que corrija un documento que ya estaba aprobado: el vigente
-- pasa a «rechazado» con su motivo y el solicitante lo vuelve a subir. Igual que el Director en 0066, pero solo con
-- la orden devuelta y el trámite con el Gestor (en_revision o pagado). Quién lleva el caso lo revisa la API.
CREATE OR REPLACE FUNCTION tramites.reabrir_documento(p_documento bigint, p_motivo text) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_usuario bigint := seguridad.usuario_actual();
    v_rol text := seguridad.rol_actual();
    v_motivo text := btrim(coalesce(p_motivo, ''));
BEGIN
    IF v_rol IS NULL OR v_rol NOT IN ('DIR', 'GES') OR v_usuario IS NULL OR v_motivo = '' THEN
        RETURN false;
    END IF;
    UPDATE tramites.documento d
       SET estado = 'rechazado', motivo_rechazo = v_motivo, revisado_por = v_usuario
      FROM tramites.tramite t
     WHERE d.documento_id = p_documento
       AND t.tramite_id = d.tramite_id
       AND CASE v_rol
               WHEN 'DIR' THEN t.estado = 'por_autorizar'
               ELSE t.estado IN ('en_revision', 'pagado')
                    AND EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                 WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta')
           END
       AND d.estado IN ('aprobado_automatico', 'aprobado_manual')
       AND NOT EXISTS (SELECT 1 FROM tramites.documento n
                        WHERE n.tramite_id = d.tramite_id AND n.tipo_documento_id = d.tipo_documento_id
                          AND n.documento_id > d.documento_id);
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    INSERT INTO tramites.documento_revision (documento_id, revisado_por, resultado, motivo)
    VALUES (p_documento, v_usuario, 'rechazado', v_motivo);
    RETURN true;
END $$;
