-- #926 (RF-CAS-01, RF-CAS-06): el Gestor ya no suelta un caso por su cuenta; PIDE soltarlo, con motivo, y el caso sigue
-- siendo suyo mientras el Director (o el Administrador) decide:
--   · aprueba y elige a otro Gestor activo, o deja que el sistema elija (el que menos casos recibió en el mes, #917);
--   · o rechaza con motivo y el caso sigue con el mismo Gestor.
-- Así el caso nunca se queda sin Gestor. La solicitud y la decisión quedan en el historial del caso:
--   · `pedir_soltar` (de = el Gestor, con su motivo);
--   · `rechazar_soltar` (de = a = el Gestor, por = quien decidió, con su motivo);
--   · al aprobar, un `reasignar` normal (lo avisa por correo el disparador de la 0120).
-- Una solicitud está pendiente si es el último movimiento de asignación del caso y el Gestor que la pidió aún lo lleva:
-- cualquier reasignación, liberación o decisión posterior la deja sin efecto.

ALTER TABLE tramites.caso_movimiento DROP CONSTRAINT caso_movimiento_tipo_check;
ALTER TABLE tramites.caso_movimiento ADD CONSTRAINT caso_movimiento_tipo_check
    CHECK (tipo IN ('tomar', 'soltar', 'reparto', 'reasignar', 'liberar', 'devolver', 'reenviar', 'pedir_soltar', 'rechazar_soltar'));
ALTER TABLE tramites.caso_movimiento
    ADD CONSTRAINT pedir_y_rechazar_soltar_con_motivo
        CHECK (tipo NOT IN ('pedir_soltar', 'rechazar_soltar') OR length(trim(motivo)) >= 5);

-- La solicitud pendiente del caso (su movimiento), o NULL.
CREATE FUNCTION tramites.soltar_pendiente(p_tramite bigint) RETURNS bigint
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.movimiento_id
      FROM (SELECT m.movimiento_id, m.tipo, m.de FROM tramites.caso_movimiento m
             WHERE m.tramite_id = p_tramite
               AND m.tipo IN ('tomar', 'soltar', 'reparto', 'reasignar', 'liberar', 'pedir_soltar', 'rechazar_soltar')
             ORDER BY m.movimiento_id DESC LIMIT 1) u
      JOIN tramites.tramite t ON t.tramite_id = p_tramite
     WHERE u.tipo = 'pedir_soltar' AND t.asignado_a = u.de
       AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
$$;

-- El Gestor que lleva el caso pide soltarlo. Devuelve 'ok', 'cerrado', 'libre', 'ajeno' o 'pendiente'.
CREATE FUNCTION tramites.pedir_soltar(p_tramite bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    t record;
    yo bigint := seguridad.usuario_actual();
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> 'GES' THEN
        RETURN 'prohibido';
    END IF;
    SELECT tramite_id, estado, asignado_a INTO t FROM tramites.tramite WHERE tramite_id = p_tramite FOR UPDATE;
    IF t.tramite_id IS NULL OR t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN 'cerrado';
    END IF;
    IF t.asignado_a IS NULL THEN
        RETURN 'libre';
    END IF;
    IF t.asignado_a <> yo THEN
        RETURN 'ajeno';
    END IF;
    IF tramites.soltar_pendiente(p_tramite) IS NOT NULL THEN
        RETURN 'pendiente';
    END IF;
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, por, motivo)
    VALUES (p_tramite, 'pedir_soltar', yo, yo, trim(p_motivo));
    RETURN 'ok';
END $$;

-- El Director o el Administrador decide. Al aprobar, con p_gestor NULL elige el sistema con la regla del reparto (#917).
-- Devuelve 'ok', 'prohibido', 'cerrado', 'sin_solicitud', 'gestor', 'propio', 'mismo' o 'sin_gestor'.
CREATE FUNCTION tramites.decidir_soltar(p_tramite bigint, p_aprobar boolean, p_gestor bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    t record;
    pedido record;
    g bigint := p_gestor;
BEGIN
    IF coalesce(seguridad.rol_actual(), '') NOT IN ('DIR', 'ADM') THEN
        RETURN 'prohibido';
    END IF;
    SELECT tramite_id, estado, asignado_a, solicitante_id INTO t FROM tramites.tramite WHERE tramite_id = p_tramite FOR UPDATE;
    IF t.tramite_id IS NULL OR t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN 'cerrado';
    END IF;
    SELECT m.de, m.motivo INTO pedido FROM tramites.caso_movimiento m WHERE m.movimiento_id = tramites.soltar_pendiente(p_tramite);
    IF pedido.de IS NULL THEN
        RETURN 'sin_solicitud';
    END IF;
    IF NOT p_aprobar THEN
        INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, a, por, motivo)
        VALUES (p_tramite, 'rechazar_soltar', pedido.de, pedido.de, seguridad.usuario_actual(), trim(p_motivo));
        RETURN 'ok';
    END IF;
    IF g IS NULL THEN
        SELECT u.usuario_id INTO g
          FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
         WHERE r.base = 'GES' AND u.estado = 'verificada' AND u.usuario_id <> t.solicitante_id
           AND u.usuario_id <> pedido.de AND tramites.atiende_casos(u.usuario_id)
         ORDER BY tramites.casos_recibidos_mes(u.usuario_id),
                  (SELECT max(m.creado_en) FROM tramites.caso_movimiento m WHERE m.a = u.usuario_id) NULLS FIRST,
                  u.usuario_id
         LIMIT 1;
        IF g IS NULL THEN
            RETURN 'sin_gestor';
        END IF;
    ELSIF NOT tramites.atiende_casos(g) THEN
        RETURN 'gestor';
    ELSIF g = t.solicitante_id THEN
        RETURN 'propio';
    ELSIF g = t.asignado_a THEN
        RETURN 'mismo';
    END IF;
    UPDATE tramites.tramite SET asignado_a = g, asignado_en = now() WHERE tramite_id = p_tramite;
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, a, por, motivo)
    VALUES (p_tramite, 'reasignar', t.asignado_a, g, seguridad.usuario_actual(),
            coalesce(nullif(trim(p_motivo), ''), 'Se aprobó soltar el caso: ' || pedido.motivo));
    RETURN 'ok';
END $$;

-- Las solicitudes pendientes, para el Director y el Administrador.
CREATE FUNCTION tramites.solicitudes_soltar()
RETURNS TABLE (folio text, tipo text, gestor_id bigint, gestor text, abiertos int, motivo text, pedido_en timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.folio::text, t.tipo::text, m.de,
           coalesce(nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), ''), u.correo::text),
           tramites.casos_abiertos(m.de), m.motivo, m.creado_en
      FROM tramites.tramite t
      JOIN tramites.caso_movimiento m ON m.movimiento_id = tramites.soltar_pendiente(t.tramite_id)
      JOIN seguridad.usuario u ON u.usuario_id = m.de
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE t.asignado_a IS NOT NULL AND seguridad.rol_actual() IN ('DIR', 'ADM')
     ORDER BY m.creado_en, t.folio
$$;

REVOKE ALL ON FUNCTION tramites.soltar_pendiente(bigint), tramites.pedir_soltar(bigint, text),
    tramites.decidir_soltar(bigint, boolean, bigint, text), tramites.solicitudes_soltar() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.soltar_pendiente(bigint), tramites.pedir_soltar(bigint, text),
    tramites.decidir_soltar(bigint, boolean, bigint, text), tramites.solicitudes_soltar() TO catastro_app;
