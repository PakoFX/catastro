-- EVE-8, parte 2 (RF-VIN-05, G10): cuando el predio solo coincide por nombre, lo decide un Gestor.
-- El ciudadano da el folio del último recibo de un predio cuyo dueño en el padrón tiene su mismo nombre, pero otra CURP
-- o RFC (un homónimo, o un padrón con la CURP mal). No ve el predio: queda una solicitud que el Gestor aprueba (se
-- vincula con medio 'gestor') o rechaza con motivo. Los datos completos de las dos personas solo los ve el Gestor.

ALTER TABLE padron.predio_vinculado DROP CONSTRAINT predio_vinculado_medio_check;
ALTER TABLE padron.predio_vinculado ADD CONSTRAINT predio_vinculado_medio_check CHECK (medio IN ('curp', 'rfc', 'gestor'));

CREATE TABLE padron.solicitud_vinculacion (
    solicitud_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id      bigint NOT NULL REFERENCES seguridad.usuario,
    persona_id      bigint NOT NULL REFERENCES padron.persona,   -- persona de la cuenta
    predio_id       bigint NOT NULL REFERENCES cartografia.predio,
    propietario_id  bigint NOT NULL REFERENCES padron.persona,   -- dueño del padrón con el mismo nombre
    creada_en       timestamptz NOT NULL DEFAULT now(),
    estado          text NOT NULL DEFAULT 'pendiente' CHECK (estado IN ('pendiente', 'aprobada', 'rechazada')),
    decidida_por    bigint REFERENCES seguridad.usuario,
    decidida_en     timestamptz,
    motivo          text,
    CONSTRAINT decision_completa CHECK ((estado = 'pendiente') = (decidida_por IS NULL)),
    CONSTRAINT rechazo_con_motivo CHECK (estado <> 'rechazada' OR length(trim(motivo)) >= 5)
);
-- Una sola solicitud pendiente por cuenta y predio.
CREATE UNIQUE INDEX solicitud_vinculacion_pendiente_ux ON padron.solicitud_vinculacion (usuario_id, predio_id) WHERE estado = 'pendiente';
CREATE INDEX solicitud_vinculacion_estado_ix ON padron.solicitud_vinculacion (estado, solicitud_id DESC);
ALTER TABLE padron.solicitud_vinculacion ENABLE ROW LEVEL SECURITY;
CREATE POLICY solicitud_vinculacion_ver ON padron.solicitud_vinculacion FOR SELECT
    USING (usuario_id = seguridad.usuario_actual() OR seguridad.rol_actual() = 'GES');
CREATE POLICY solicitud_vinculacion_alta ON padron.solicitud_vinculacion FOR INSERT
    WITH CHECK (usuario_id = seguridad.usuario_actual() AND seguridad.rol_actual() IN ('CIU', 'MOR') AND estado = 'pendiente');
GRANT SELECT, INSERT ON padron.solicitud_vinculacion TO catastro_app;
GRANT USAGE ON SEQUENCE padron.solicitud_vinculacion_solicitud_id_seq TO catastro_app;
CREATE TRIGGER aud_solicitud_vinculacion AFTER INSERT OR UPDATE ON padron.solicitud_vinculacion
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('solicitud_id');

-- Dueños vigentes del predio cuyo último recibo tiene ese folio, con su nombre y el de la cuenta, para comparar en
-- Catastro.Core (Nombres.Coinciden). Se saltan: la persona de la cuenta, los predios que ya ve y los dueños que ya
-- probaron su identidad con otra cuenta (como en las sugerencias).
CREATE FUNCTION padron.duenos_por_folio(p_folio text)
RETURNS TABLE (predio_id bigint, propietario_id bigint, nombre_dueno text, nombre_cuenta text, persona_cuenta bigint)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    WITH cuenta AS (
        SELECT pe.persona_id, coalesce(pe.razon_social, concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS nombre
          FROM seguridad.usuario u JOIN padron.persona pe USING (persona_id)
         WHERE u.usuario_id = seguridad.usuario_actual() AND seguridad.rol_actual() IN ('CIU', 'MOR'))
    SELECT pp.predio_id, dp.persona_id,
           coalesce(dp.razon_social, concat_ws(' ', dp.nombres, dp.apellido_paterno, dp.apellido_materno)), c.nombre, c.persona_id
      FROM cuenta c
      JOIN padron.propietario_predio pp ON upper_inf(pp.vigencia)
      JOIN padron.persona dp ON dp.persona_id = pp.persona_id AND NOT dp.provisional
      JOIN cartografia.predio p ON p.predio_id = pp.predio_id AND p.estado <> 'baja'
     WHERE (SELECT h.folio_recibo FROM padron.historial_predial h
             WHERE h.predio_id = pp.predio_id AND h.folio_recibo IS NOT NULL
             ORDER BY h.ejercicio DESC, h.periodo DESC LIMIT 1) = p_folio
       AND dp.persona_id <> c.persona_id
       AND NOT EXISTS (SELECT 1 FROM seguridad.usuario o
                        WHERE o.persona_id = dp.persona_id AND o.identidad_probada AND o.usuario_id <> seguridad.usuario_actual())
       AND NOT EXISTS (SELECT 1 FROM padron.predio_vinculado v WHERE v.persona_id = c.persona_id AND v.predio_id = pp.predio_id)
$$;
REVOKE EXECUTE ON FUNCTION padron.duenos_por_folio(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.duenos_por_folio(text) TO catastro_app;

-- Solicitudes con sus datos. El Gestor ve todo; la cuenta ve las suyas solo con colonia, tipo y los últimos 4 dígitos.
CREATE FUNCTION padron.solicitudes_vinculacion(p_estado text, p_id bigint)
RETURNS TABLE (id bigint, estado text, colonia text, tipo_predio text, termina_en text, creada_en timestamptz,
               motivo text, predio uuid, clave text, cuenta_nombre text, cuenta_curp text, cuenta_correo text,
               dueno_nombre text, dueno_curp text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT s.solicitud_id, s.estado, col.nombre, p.tipo_predio::text, right(p.clave_catastral, 4), s.creada_en, s.motivo,
           CASE WHEN g THEN p.uuid_publico END, CASE WHEN g THEN p.clave_catastral::text END,
           CASE WHEN g THEN coalesce(ce.razon_social, concat_ws(' ', ce.nombres, ce.apellido_paterno, ce.apellido_materno)) END,
           CASE WHEN g THEN coalesce(ce.curp::text, ce.curp_declarada::text, ce.rfc::text, ce.rfc_declarado::text) END,
           CASE WHEN g THEN u.correo::text END,
           CASE WHEN g THEN coalesce(de.razon_social, concat_ws(' ', de.nombres, de.apellido_paterno, de.apellido_materno)) END,
           CASE WHEN g THEN coalesce(de.curp::text, de.rfc::text) END
      FROM (SELECT seguridad.rol_actual() = 'GES' AS g) r
      JOIN padron.solicitud_vinculacion s ON r.g OR s.usuario_id = seguridad.usuario_actual()
      JOIN seguridad.usuario u ON u.usuario_id = s.usuario_id
      JOIN padron.persona ce ON ce.persona_id = s.persona_id
      JOIN padron.persona de ON de.persona_id = s.propietario_id
      JOIN cartografia.predio p ON p.predio_id = s.predio_id
      LEFT JOIN cartografia.colonia col ON col.colonia_id = p.colonia_id
     WHERE (p_estado IS NULL OR s.estado = p_estado) AND (p_id IS NULL OR s.solicitud_id = p_id)
     ORDER BY s.solicitud_id DESC
     LIMIT 200
$$;
REVOKE EXECUTE ON FUNCTION padron.solicitudes_vinculacion(text, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.solicitudes_vinculacion(text, bigint) TO catastro_app;

-- El Gestor decide. Regresa el motivo si no se puede; NULL si se aplicó. Al aprobar se vincula solo si esa persona
-- sigue siendo dueña del predio.
CREATE FUNCTION padron.decidir_vinculacion(p_solicitud bigint, p_aprueba boolean, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v padron.solicitud_vinculacion;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrada';
    END IF;
    SELECT * INTO v FROM padron.solicitud_vinculacion WHERE solicitud_id = p_solicitud FOR UPDATE;
    IF NOT FOUND THEN
        RETURN 'no_encontrada';
    ELSIF v.estado <> 'pendiente' THEN
        RETURN 'La solicitud ya se decidió';
    END IF;
    IF p_aprueba THEN
        IF NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.propietario_id AND upper_inf(pp.vigencia)) THEN
            RETURN 'El predio cambió de dueño desde la solicitud; recházala';
        END IF;
        INSERT INTO padron.predio_vinculado (persona_id, predio_id, propietario_id, medio)
        VALUES (v.persona_id, v.predio_id, v.propietario_id, 'gestor') ON CONFLICT (persona_id, predio_id) DO NOTHING;
    END IF;
    UPDATE padron.solicitud_vinculacion
       SET estado = CASE WHEN p_aprueba THEN 'aprobada' ELSE 'rechazada' END,
           decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo = nullif(trim(p_motivo), '')
     WHERE solicitud_id = p_solicitud;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION padron.decidir_vinculacion(bigint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.decidir_vinculacion(bigint, boolean, text) TO catastro_app;
