-- RF-CAS-04 (#234, MIG-1): cuando el Director regresa una constancia a observaciones dice qué documento debe
-- corregir el solicitante. Ese documento, ya aprobado, pasa a «rechazado» con el motivo del Director, así que el
-- solicitante lo puede volver a subir; sin esto el trámite quedaba en observaciones sin nada que corregir.
-- El Director no actualiza tramites.documento ni registra revisiones por RLS (solo el Gestor): esta función hace
-- solo eso, solo para el Director, solo con el trámite «por autorizar» y solo sobre el documento vigente y aprobado.
-- La revisión queda a su nombre en tramites.documento_revision.
CREATE FUNCTION tramites.reabrir_documento(p_documento bigint, p_motivo text) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_director bigint := seguridad.usuario_actual();
    v_motivo text := btrim(coalesce(p_motivo, ''));
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' OR v_director IS NULL OR v_motivo = '' THEN
        RETURN false;
    END IF;
    UPDATE tramites.documento d
       SET estado = 'rechazado', motivo_rechazo = v_motivo, revisado_por = v_director
      FROM tramites.tramite t
     WHERE d.documento_id = p_documento
       AND t.tramite_id = d.tramite_id
       AND t.estado = 'por_autorizar'
       AND d.estado IN ('aprobado_automatico', 'aprobado_manual')
       AND NOT EXISTS (SELECT 1 FROM tramites.documento n
                        WHERE n.tramite_id = d.tramite_id AND n.tipo_documento_id = d.tipo_documento_id
                          AND n.documento_id > d.documento_id);
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    INSERT INTO tramites.documento_revision (documento_id, revisado_por, resultado, motivo)
    VALUES (p_documento, v_director, 'rechazado', v_motivo);
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION tramites.reabrir_documento(bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.reabrir_documento(bigint, text) TO catastro_app;
