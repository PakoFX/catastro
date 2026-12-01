-- =====================================================================
-- 0042 · Predial en línea (RF-PAG-09), bienes exentos (RF-MOV-10) y
-- predios de otra persona (RF-MOR-03..05)
-- =====================================================================

-- 1) Predial en línea -----------------------------------------------------
-- Un renglón de la orden es una tarifa o un bimestre del historial.
ALTER TABLE pagos.orden_pago_concepto
    ALTER COLUMN tarifa_id DROP NOT NULL,
    ADD COLUMN historial_id bigint REFERENCES padron.historial_predial,
    ADD CONSTRAINT tarifa_o_bimestre CHECK ((tarifa_id IS NULL) <> (historial_id IS NULL));
CREATE INDEX orden_concepto_historial_ix ON pagos.orden_pago_concepto (historial_id) WHERE historial_id IS NOT NULL;

-- Solo el sistema (el pago confirmado por Openpay) abona: ninguna sesión toca el historial.
CREATE FUNCTION padron.fn_historial_solo_sistema() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> '' THEN
        RAISE EXCEPTION 'el predial solo lo abona un pago confirmado' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER historial_solo_sistema BEFORE INSERT OR UPDATE ON padron.historial_predial
    FOR EACH ROW EXECUTE FUNCTION padron.fn_historial_solo_sistema();
CREATE TRIGGER aud_historial_predial AFTER UPDATE ON padron.historial_predial
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('historial_id');

-- ¿Alguien más tiene una orden viva de predial sobre este predio? (RLS no lo mostraría.)
CREATE FUNCTION tramites.predial_de_otro(p_predio bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1 FROM tramites.tramite t
                     JOIN tramites.tramite_predio tp USING (tramite_id)
                     JOIN pagos.orden_pago o USING (tramite_id)
                    WHERE tp.predio_id = p_predio AND t.tipo = 'predial' AND t.estado = 'por_pagar'
                      AND t.solicitante_id <> seguridad.usuario_actual()
                      AND o.estado = 'pendiente' AND o.fecha_limite > now())
$$;
REVOKE EXECUTE ON FUNCTION tramites.predial_de_otro(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.predial_de_otro(bigint) TO catastro_app;

-- Al cambiar el estado de una orden ligada a un predio se abona todo o nada. Regresa el motivo si no se pudo.
CREATE FUNCTION padron.abonar_predial(p_orden bigint) RETURNS text LANGUAGE plpgsql AS $$
DECLARE
    v_esperados int;
    v_abonados  int;
BEGIN
    -- Sin un cargo confirmado por Openpay por el monto exacto de la orden no se abona nada.
    IF coalesce(seguridad.rol_actual(), '') <> '' OR NOT EXISTS (
        SELECT 1 FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
         WHERE o.orden_pago_id = p_orden AND p.estado = 'completed' AND p.monto = o.monto) THEN
        RETURN 'no hay un pago confirmado de esa orden';
    END IF;
    PERFORM 1 FROM padron.historial_predial h JOIN pagos.orden_pago_concepto c USING (historial_id)
      WHERE c.orden_pago_id = p_orden ORDER BY h.historial_id FOR UPDATE OF h;
    SELECT count(*) INTO v_esperados FROM pagos.orden_pago_concepto WHERE orden_pago_id = p_orden AND historial_id IS NOT NULL;
    SELECT count(*) INTO v_abonados FROM pagos.orden_pago_concepto c JOIN padron.historial_predial h USING (historial_id)
     WHERE c.orden_pago_id = p_orden AND h.saldo = c.monto;
    IF v_esperados = 0 OR v_abonados <> v_esperados THEN
        RETURN 'el predial de esos bimestres ya cambió; hay que devolver el pago';
    END IF;
    UPDATE padron.historial_predial h
       SET pagado = h.pagado + c.monto, fecha_pago = (now() AT TIME ZONE 'America/Mexico_City')::date
      FROM pagos.orden_pago_concepto c
     WHERE c.orden_pago_id = p_orden AND c.historial_id = h.historial_id;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION padron.abonar_predial(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.abonar_predial(bigint) TO catastro_app;

-- 2) Bien municipal, ejido o institución (RF-MOV-10) ----------------------
ALTER TABLE tramites.tramite ADD COLUMN de_oficio boolean NOT NULL DEFAULT false;
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a) VALUES
    ('DOCUMENTO_EXENTO', 'Documento que acredita el bien municipal, ejido o institución', 'ambas')
ON CONFLICT (clave) DO NOTHING;
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, motivos)
SELECT 'alta', tipo_documento_id, NULL, true, ARRAY['exento'] FROM catalogo.tipo_documento WHERE clave = 'DOCUMENTO_EXENTO'
ON CONFLICT DO NOTHING;
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('movimiento:abrir:exento', 'Abrir el alta de un bien municipal, ejido o institución');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'movimiento:abrir:exento' FROM seguridad.rol WHERE clave = 'GES';

-- 3) Predios de otra persona ----------------------------------------------
-- Carta poder en el alta de otra persona (la obliga el expediente cuando quien pide no es el titular).
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, condicion)
SELECT 'alta', tipo_documento_id, NULL, false, 'Solo si el predio es de otra persona: instrumento público o carta poder notariada'
  FROM catalogo.tipo_documento WHERE clave = 'CARTA_PODER'
ON CONFLICT DO NOTHING;

-- La persona a cuyo nombre se pidió un alta pasa al padrón (o es la que ya estaba) al autorizarse.
CREATE FUNCTION padron.confirmar_titular(p_tramite bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v padron.persona;
    v_destino bigint;
    v_rep bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN 'solo el Director autoriza el alta';
    END IF;
    SELECT p.* INTO v FROM tramites.tramite t JOIN padron.persona p ON p.persona_id = t.titular_id
     WHERE t.tramite_id = p_tramite AND NOT EXISTS (SELECT 1 FROM seguridad.usuario u WHERE u.persona_id = p.persona_id) FOR UPDATE OF p;
    IF v.persona_id IS NULL OR NOT v.provisional THEN
        RETURN NULL;
    END IF;
    SELECT persona_id INTO v_destino FROM padron.persona
     WHERE tipo_persona = v.tipo_persona
       AND CASE WHEN v.tipo_persona = 'fisica' THEN curp = v.curp_declarada ELSE rfc = v.rfc_declarado END;
    IF v_destino IS NOT NULL THEN
        UPDATE tramites.tramite SET titular_id = v_destino WHERE tramite_id = p_tramite;
        RETURN NULL;
    END IF;
    IF v.tipo_persona = 'moral' THEN
        SELECT coalesce(f.persona_id, r.persona_id) INTO v_rep
          FROM padron.persona r LEFT JOIN padron.persona f ON f.curp = r.curp_declarada WHERE r.persona_id = v.representante_id;
        UPDATE padron.persona SET provisional = false, curp = curp_declarada WHERE persona_id = v_rep AND provisional;
    END IF;
    UPDATE padron.persona
       SET provisional = false, curp = curp_declarada, representante_id = coalesce(v_rep, representante_id),
           rfc = CASE WHEN EXISTS (SELECT 1 FROM padron.persona o WHERE o.rfc = v.rfc_declarado) THEN NULL ELSE rfc_declarado END
     WHERE persona_id = v.persona_id;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION padron.confirmar_titular(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.confirmar_titular(bigint) TO catastro_app;

-- Seguir un predio ajeno con permiso del dueño (RF-MOR-03).
CREATE TABLE padron.seguimiento (
    seguimiento_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id     bigint NOT NULL REFERENCES seguridad.usuario,
    clave          text NOT NULL,                              -- la que escribió, exista o no
    predio_id      bigint REFERENCES cartografia.predio,       -- NULL si no está en el padrón: nadie lo sabe
    motivo         text NOT NULL,
    estado         text NOT NULL DEFAULT 'pendiente' CHECK (estado IN ('pendiente', 'aceptado', 'rechazado', 'retirado')),
    decidido_por   bigint REFERENCES seguridad.usuario,
    decidido_en    timestamptz,
    creado_en      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT decision_completa CHECK ((estado = 'pendiente') = (decidido_por IS NULL))
);
CREATE UNIQUE INDEX seguimiento_uno_vivo ON padron.seguimiento (usuario_id, clave) WHERE estado IN ('pendiente', 'aceptado');
CREATE INDEX seguimiento_predio_ix ON padron.seguimiento (predio_id) WHERE estado IN ('pendiente', 'aceptado');
ALTER TABLE padron.seguimiento ENABLE ROW LEVEL SECURITY;
CREATE POLICY seguimiento_mio ON padron.seguimiento FOR SELECT USING (usuario_id = seguridad.usuario_actual());
GRANT SELECT ON padron.seguimiento TO catastro_app;
CREATE TRIGGER aud_seguimiento AFTER INSERT OR UPDATE ON padron.seguimiento
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('seguimiento_id');

-- La respuesta es la misma exista o no el predio. Regresa el motivo solo si es del propio solicitante.
CREATE FUNCTION padron.pedir_seguimiento(p_clave text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'MOR' OR seguridad.dueno_actual() IS NULL THEN
        RETURN 'Solo una persona moral o notaría validada puede seguir predios ajenos';
    END IF;
    IF EXISTS (SELECT 1 FROM padron.seguimiento WHERE usuario_id = seguridad.usuario_actual() AND clave = p_clave AND estado IN ('pendiente', 'aceptado')) THEN
        RETURN 'Ya pediste seguir ese predio';
    END IF;
    IF (SELECT count(*) FROM padron.seguimiento WHERE usuario_id = seguridad.usuario_actual() AND creado_en > now() - interval '1 day') >= 20 THEN
        RETURN 'Llegaste al límite de 20 solicitudes por día';
    END IF;
    INSERT INTO padron.seguimiento (usuario_id, clave, predio_id, motivo)
    VALUES (seguridad.usuario_actual(), p_clave, (SELECT predio_id FROM cartografia.predio WHERE clave_catastral = p_clave AND estado <> 'baja'), p_motivo);
    RETURN NULL;
END $$;

-- Lo que ve el dueño: quién quiere seguir sus predios y a quién ya dejó.
CREATE FUNCTION padron.seguimientos_de_mis_predios()
RETURNS TABLE (seguimiento_id bigint, clave text, quien text, motivo text, estado text, creado_en timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT s.seguimiento_id, s.clave, coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)),
           s.motivo, s.estado, s.creado_en
      FROM padron.seguimiento s
      JOIN seguridad.usuario u USING (usuario_id)
      JOIN padron.persona pe USING (persona_id)
     WHERE s.estado IN ('pendiente', 'aceptado')
       AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = s.predio_id AND upper_inf(pp.vigencia) AND pp.persona_id = seguridad.dueno_actual())
     ORDER BY s.creado_en DESC
$$;

CREATE FUNCTION padron.decidir_seguimiento(p_id bigint, p_estado text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_estado text;
BEGIN
    SELECT s.estado INTO v_estado FROM padron.seguimiento s
     WHERE s.seguimiento_id = p_id
       AND EXISTS (SELECT 1 FROM padron.propietario_predio pp
                    WHERE pp.predio_id = s.predio_id AND upper_inf(pp.vigencia) AND pp.persona_id = seguridad.dueno_actual())
       FOR UPDATE OF s;
    IF v_estado IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF (v_estado, p_estado) NOT IN (('pendiente', 'aceptado'), ('pendiente', 'rechazado'), ('aceptado', 'retirado')) THEN
        RETURN 'Esa solicitud ya se decidió';
    END IF;
    UPDATE padron.seguimiento SET estado = p_estado, decidido_por = seguridad.usuario_actual(), decidido_en = now() WHERE seguimiento_id = p_id;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION padron.pedir_seguimiento(text, text), padron.seguimientos_de_mis_predios(), padron.decidir_seguimiento(bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.pedir_seguimiento(text, text), padron.seguimientos_de_mis_predios(), padron.decidir_seguimiento(bigint, text) TO catastro_app;

-- Con permiso del dueño se ve el predio; si cambia de dueño, el permiso deja de valer.
CREATE FUNCTION padron.predio_seguido(p_predio bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1 FROM padron.seguimiento s
                     JOIN seguridad.usuario d ON d.usuario_id = s.decidido_por
                     JOIN padron.propietario_predio pp ON pp.predio_id = s.predio_id AND pp.persona_id = d.persona_id AND upper_inf(pp.vigencia)
                    WHERE s.predio_id = p_predio AND s.usuario_id = seguridad.usuario_actual() AND s.estado = 'aceptado')
$$;
REVOKE EXECUTE ON FUNCTION padron.predio_seguido(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.predio_seguido(bigint) TO catastro_app;
CREATE POLICY predio_seguido ON cartografia.predio FOR SELECT
    USING (seguridad.rol_actual() = 'MOR' AND seguridad.dueno_actual() IS NOT NULL
           AND predio_id IN (SELECT s.predio_id FROM padron.seguimiento s WHERE s.usuario_id = seguridad.usuario_actual() AND s.estado = 'aceptado')
           AND padron.predio_seguido(predio_id));

-- 4) Las políticas de lectura se evalúan una vez por consulta, no por predio (184 mil): rol y dueño como subconsultas.
ALTER POLICY predio_personal ON cartografia.predio USING ((SELECT seguridad.rol_actual()) IN ('GES', 'DIR'));
ALTER POLICY predio_ciudadano ON cartografia.predio
    USING ((SELECT seguridad.rol_actual()) IN ('CIU', 'MOR') AND predio_id IN (
        SELECT pp.predio_id FROM padron.propietario_predio pp WHERE pp.persona_id = (SELECT seguridad.dueno_actual()) AND upper_inf(pp.vigencia)));
ALTER POLICY predio_ciudadano_vinculado ON cartografia.predio
    USING ((SELECT seguridad.rol_actual()) IN ('CIU', 'MOR')
           AND ((SELECT seguridad.rol_actual()) = 'CIU' OR (SELECT seguridad.dueno_actual()) IS NOT NULL)
           AND predio_id IN (SELECT v.predio_id FROM padron.predio_vinculado v WHERE v.persona_id = (SELECT seguridad.persona_actual())));
ALTER POLICY predio_notaria ON cartografia.predio
    USING ((SELECT seguridad.rol_actual()) = 'MOR' AND (SELECT seguridad.dueno_actual()) IS NOT NULL AND predio_id IN (
        SELECT ip.predio_id FROM padron.instrumento_predio ip
          JOIN padron.instrumento_publico i USING (instrumento_id)
          JOIN seguridad.usuario u ON u.notaria_id = i.notaria_id
         WHERE u.usuario_id = (SELECT seguridad.usuario_actual())));
ALTER POLICY predio_seguido ON cartografia.predio
    USING ((SELECT seguridad.rol_actual()) = 'MOR' AND (SELECT seguridad.dueno_actual()) IS NOT NULL
           AND predio_id IN (SELECT s.predio_id FROM padron.seguimiento s
                              WHERE s.usuario_id = (SELECT seguridad.usuario_actual()) AND s.estado = 'aceptado' AND padron.predio_seguido(s.predio_id)));
