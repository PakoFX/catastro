-- =====================================================================
-- 0025 · Cambio de propietario (RF-MOV-02)
-- El comprador (ciudadano) lo pide con la clave catastral y sube INE y
-- escritura; ventanilla revisa; el propietario vigente tiene un plazo para
-- oponerse (el predio pasa a controversia y la resuelve el Director); al
-- autorizar, la propiedad vigente cierra y el comprador entra. Nada se borra.
-- =====================================================================

-- 1) Requisitos: identidad del comprador y escritura.
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio)
SELECT 'cambio_propietario'::catalogo.tipo_tramite, d.tipo_documento_id, d.aplica_a::text::catalogo.tipo_persona, true
  FROM catalogo.tipo_documento d WHERE d.clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER')
UNION ALL
SELECT 'cambio_propietario', d.tipo_documento_id, NULL, true FROM catalogo.tipo_documento d WHERE d.clave = 'ESCRITURA';

-- 2) Plazo de oposición, la oposición y su resolución (una por trámite).
CREATE TABLE tramites.oposicion (
    tramite_id        bigint PRIMARY KEY REFERENCES tramites.tramite,
    plazo             date NOT NULL,                       -- último día para oponerse
    persona_id        bigint REFERENCES padron.persona,    -- el propietario que se opuso
    motivo            text,
    opuesta_en        timestamptz,
    a_favor           text CHECK (a_favor IN ('comprador', 'propietario')),
    motivo_resolucion text,
    resuelta_por      bigint REFERENCES seguridad.usuario,
    resuelta_en       timestamptz,
    CONSTRAINT oposicion_completa CHECK ((persona_id IS NULL) = (opuesta_en IS NULL) AND (persona_id IS NULL) = (motivo IS NULL)),
    CONSTRAINT resolucion_completa CHECK ((a_favor IS NULL) = (resuelta_en IS NULL) AND (a_favor IS NULL OR persona_id IS NOT NULL))
);
GRANT SELECT, INSERT, UPDATE ON tramites.oposicion TO catastro_app;

-- 3) El comprador todavía no ve el predio (RLS). Esta búsqueda corre con permisos del
--    dueño y solo regresa el id y, si no se puede, el motivo. Nunca datos del propietario.
CREATE FUNCTION tramites.predio_para_compra(p_clave text)
RETURNS TABLE (predio_id bigint, motivo text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p.predio_id,
           CASE
               WHEN p.estado <> 'activo' THEN 'El predio no está activo'
               WHEN EXISTS (SELECT 1 FROM padron.propietario_predio pp
                             WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
                               AND pp.persona_id = seguridad.persona_actual())
                   THEN 'Ya eres propietario de este predio'
               WHEN NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
                   THEN 'El predio no tiene propietario registrado; acude a ventanilla'
               WHEN EXISTS (SELECT 1 FROM tramites.tramite_predio tp
                              JOIN tramites.tramite t USING (tramite_id)
                             WHERE tp.predio_id = p.predio_id
                               AND t.tipo IN ('cambio_propietario', 'fusion', 'subdivision', 'baja')
                               AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
                   THEN 'El predio ya tiene un movimiento en curso'
           END
      FROM cartografia.predio p
     WHERE p.clave_catastral = p_clave
$$;
REVOKE EXECUTE ON FUNCTION tramites.predio_para_compra(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.predio_para_compra(text) TO catastro_app;

-- 4) Lo que el propietario vigente ve: cambios de propietario pedidos sobre sus predios
--    (el trámite es del comprador; RLS no se lo mostraría).
CREATE FUNCTION tramites.oposiciones_pendientes()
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
     WHERE t.estado = 'por_autorizar' AND o.a_favor IS NULL
       AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = tp.predio_id AND upper_inf(pp.vigencia)
                      AND pp.persona_id = seguridad.persona_actual())
     ORDER BY o.plazo
$$;
REVOKE EXECUTE ON FUNCTION tramites.oposiciones_pendientes() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.oposiciones_pendientes() TO catastro_app;

-- 5) El propietario vigente se opone dentro del plazo: queda registrada y el predio
--    pasa a controversia (RF-MOV-02). Regresa el motivo si no se puede; NULL si se aplicó.
CREATE FUNCTION tramites.oponerse(p_folio text, p_motivo text)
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
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario' AND t.estado = 'por_autorizar'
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
REVOKE EXECUTE ON FUNCTION tramites.oponerse(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.oponerse(text, text) TO catastro_app;
