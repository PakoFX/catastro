-- =====================================================================
-- 0008 · Administración (RF-ADM-01/02): tarifas con historial, índices
-- para las tablas del backoffice y permisos de la app sobre tarifas.
-- =====================================================================

-- Tarifas vigentes del prototipo (los montos que la página pública mostraba fijos).
INSERT INTO catalogo.tarifa (tipo_tramite, concepto, monto, vigencia) VALUES
    ('cedula',    'Cédula catastral',        969.98, daterange('2026-01-01', NULL)),
    ('no_adeudo', 'Constancia de no adeudo', 200.00, daterange('2026-01-01', NULL));

-- RF-ADM-01: una tarifa nunca se edita en su lugar. Una versión nueva cierra la
-- anterior (solo se le pone fin a la vigencia); el monto, el concepto y el
-- inicio de una versión publicada no cambian.
CREATE FUNCTION catalogo.fn_tarifa_historial() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Las tarifas no se borran; publica una versión nueva' USING ERRCODE = 'P0007';
    END IF;
    IF NEW.monto IS DISTINCT FROM OLD.monto
       OR NEW.tipo_tramite IS DISTINCT FROM OLD.tipo_tramite
       OR NEW.concepto IS DISTINCT FROM OLD.concepto
       OR NEW.unidad_cobro IS DISTINCT FROM OLD.unidad_cobro
       OR lower(NEW.vigencia) IS DISTINCT FROM lower(OLD.vigencia) THEN
        RAISE EXCEPTION 'Tarifa inmutable: solo se cierra su vigencia' USING ERRCODE = 'P0007';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER tarifa_historial BEFORE UPDATE OR DELETE ON catalogo.tarifa
    FOR EACH ROW EXECUTE FUNCTION catalogo.fn_tarifa_historial();

-- Cambios de tarifas en la bitácora (los de usuarios y roles ya se auditan desde 0001).
CREATE TRIGGER aud_tarifa AFTER INSERT OR UPDATE ON catalogo.tarifa
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('tarifa_id');

-- La app publica versiones de tarifa y cierra la anterior; nada más del catálogo.
GRANT INSERT, UPDATE ON catalogo.tarifa TO catastro_app;
GRANT USAGE ON SEQUENCE catalogo.tarifa_tarifa_id_seq TO catastro_app;

-- Revocar sesiones por usuario y "último acceso" en la lista de usuarios.
CREATE INDEX sesion_usuario_ix ON seguridad.sesion (usuario_id, ultimo_uso DESC);
-- Filtros por fecha de la bitácora (crece en orden de tiempo, como registro_solicitud).
CREATE INDEX bitacora_fecha_brin ON auditoria.bitacora USING brin (fecha_hora);
-- Altas de los últimos 30 días en el panel.
CREATE INDEX usuario_creado_ix ON seguridad.usuario (creado_en);

-- Usuarios como los ve el backoffice: sin hash de contraseña ni secreto TOTP,
-- con el estado ya traducido (el bloqueo temporal por intentos cuenta como bloqueado).
CREATE VIEW seguridad.v_usuario_admin AS
SELECT u.usuario_id,
       coalesce(p.razon_social, concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)) AS nombre,
       u.correo::text AS correo,
       r.clave::text AS rol,
       r.nombre AS rol_nombre,
       CASE WHEN u.estado = 'baja' THEN 'baja'
            WHEN u.estado = 'bloqueada' OR u.bloqueado_hasta > now() THEN 'bloqueado'
            WHEN u.estado = 'pendiente' THEN 'sin_verificar'
            ELSE 'activo' END AS estado,
       u.totp_secreto_cifrado IS NOT NULL AS tiene_totp,
       (SELECT max(s.ultimo_uso) FROM seguridad.sesion s WHERE s.usuario_id = u.usuario_id) AS ultimo_acceso,
       u.creado_en,
       u.correo_verificado_en IS NOT NULL AS correo_verificado,
       u.celular_verificado_en IS NOT NULL AS celular_verificado,
       u.intentos_fallidos,
       u.bloqueado_hasta
  FROM seguridad.usuario u
  JOIN seguridad.rol r USING (rol_id)
  JOIN padron.persona p USING (persona_id);

GRANT SELECT ON seguridad.v_usuario_admin TO catastro_app;
