-- #683 (RF-CAS-05, RF-CAS-06): al repartir o reasignar un caso se avisa por correo al Gestor que lo recibe y al que
-- lo pierde. Lo encola un disparador sobre el historial del caso, así cubre los dos caminos.
CREATE FUNCTION tramites.fn_avisar_caso() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO auditoria.cola_trabajo (tipo, payload)
    VALUES ('avisar_caso', jsonb_build_object('tipo', 'avisar_caso', 'movimiento_id', NEW.movimiento_id));
    RETURN NULL;
END $$;
CREATE TRIGGER avisar_caso AFTER INSERT ON tramites.caso_movimiento
    FOR EACH ROW WHEN (NEW.tipo IN ('reparto', 'reasignar')) EXECUTE FUNCTION tramites.fn_avisar_caso();

CREATE INDEX caso_movimiento_de_ix ON tramites.caso_movimiento (de, creado_en);

-- A quién se le avisa de un movimiento. Solo el sistema (el worker) lo consulta.
CREATE FUNCTION tramites.avisos_de_caso(p_movimiento bigint)
RETURNS TABLE (correo text, recibe boolean, folio text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.correo::text, u.usuario_id = m.a, t.folio::text
      FROM tramites.caso_movimiento m
      JOIN tramites.tramite t USING (tramite_id)
      JOIN seguridad.usuario u ON u.usuario_id IN (m.a, m.de)
     WHERE m.movimiento_id = p_movimiento AND u.estado = 'verificada' AND coalesce(seguridad.rol_actual(), '') = ''
$$;
REVOKE EXECUTE ON FUNCTION tramites.avisos_de_caso(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.avisos_de_caso(bigint) TO catastro_app;
