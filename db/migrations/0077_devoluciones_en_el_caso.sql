-- MIG-9 (#308, RF-CAS-05): cada devolución del Director queda en el historial del caso, con fecha, quién y motivo, y el
-- caso se ve «devuelto» hasta que vuelve a esperar al Director.
--
-- 1. `caso_movimiento` acepta `devolver` (el Director, con motivo) y `reenviar` (el caso vuelve con el Director).
-- 2. `tramites.registrar_devolucion(folio, motivo)`: la llama la API cuando el Director devuelve los cobros, regresa el
--    trazo, regresa la cédula o la constancia, o devuelve la baja o el cambio de propietario.
-- 3. El reenvío lo registran disparadores, venga de donde venga: el trámite pasa a «por autorizar», la orden de trabajo
--    vuelve a «por autorizar» o hay cobros nuevos. Solo cuenta si la última devolución sigue pendiente.
-- 4. `tramites.devolucion_pendiente(tramite)`: el motivo de la última devolución sin reenvío, si el trámite sigue
--    abierto. Lo usan la bandeja y el caso.

ALTER TABLE tramites.caso_movimiento DROP CONSTRAINT caso_movimiento_tipo_check;
ALTER TABLE tramites.caso_movimiento ADD CONSTRAINT caso_movimiento_tipo_check
    CHECK (tipo IN ('tomar', 'soltar', 'reparto', 'reasignar', 'liberar', 'devolver', 'reenviar'));
ALTER TABLE tramites.caso_movimiento
    ADD CONSTRAINT devolver_con_motivo CHECK (tipo <> 'devolver' OR length(trim(motivo)) > 0);

-- El Director devuelve: el movimiento va al Gestor que lleva el caso (si alguien lo lleva).
CREATE FUNCTION tramites.registrar_devolucion(p_folio text, p_motivo text) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_usuario bigint := seguridad.usuario_actual();
    v_motivo text := btrim(coalesce(p_motivo, ''));
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' OR v_usuario IS NULL OR v_motivo = '' THEN
        RETURN false;
    END IF;
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, a, por, motivo)
    SELECT t.tramite_id, 'devolver', t.asignado_a, v_usuario, v_motivo
      FROM tramites.tramite t
     WHERE t.folio = p_folio;
    RETURN FOUND;
END $$;

-- Lo marca como reenviado solo si la última devolución sigue pendiente. El sistema (sin usuario) también reenvía.
CREATE FUNCTION tramites.registrar_reenvio(p_tramite bigint) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, por)
    SELECT t.tramite_id, 'reenviar', t.asignado_a, seguridad.usuario_actual()
      FROM tramites.tramite t
     WHERE t.tramite_id = p_tramite
       AND (SELECT m.tipo FROM tramites.caso_movimiento m
             WHERE m.tramite_id = p_tramite AND m.tipo IN ('devolver', 'reenviar')
             ORDER BY m.movimiento_id DESC LIMIT 1) = 'devolver'
$$;

CREATE FUNCTION tramites.fn_reenvio() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    PERFORM tramites.registrar_reenvio(NEW.tramite_id);
    RETURN NULL;
END $$;

CREATE TRIGGER reenvio_tramite AFTER INSERT ON tramites.tramite_evento
    FOR EACH ROW WHEN (NEW.a_estado = 'por_autorizar') EXECUTE FUNCTION tramites.fn_reenvio();
CREATE TRIGGER reenvio_orden_trabajo AFTER UPDATE OF estado ON tramites.orden_trabajo
    FOR EACH ROW WHEN (NEW.estado::text = 'por_autorizar' AND OLD.estado IS DISTINCT FROM NEW.estado)
    EXECUTE FUNCTION tramites.fn_reenvio();
CREATE TRIGGER reenvio_cobros AFTER INSERT ON pagos.orden_pago
    FOR EACH ROW WHEN (NEW.estado IN ('por_autorizar', 'pendiente')) EXECUTE FUNCTION tramites.fn_reenvio();

-- Con los permisos de quien consulta: la RLS de caso_movimiento ya deja ver solo al personal.
CREATE FUNCTION tramites.devolucion_pendiente(p_tramite bigint) RETURNS text
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    SELECT CASE WHEN u.tipo = 'devolver' THEN u.motivo END
      FROM (SELECT m.tipo, m.motivo FROM tramites.caso_movimiento m
             WHERE m.tramite_id = p_tramite AND m.tipo IN ('devolver', 'reenviar')
             ORDER BY m.movimiento_id DESC LIMIT 1) u
      JOIN tramites.tramite t ON t.tramite_id = p_tramite
     WHERE t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
$$;
