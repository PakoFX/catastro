-- #768: cada intento de inicio de sesión, con su IP, para que el Administrador vea los fallidos y detecte ráfagas.
-- Solo se inserta: es historial. El contador de seguridad.usuario sigue decidiendo el bloqueo (RF-CTA-06).
CREATE TABLE seguridad.intento_acceso (
    intento_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id   bigint REFERENCES seguridad.usuario,          -- vacío si el correo, CURP o RFC no tiene cuenta
    ip           inet,
    user_agent   text,
    exito        boolean NOT NULL,
    motivo       text CHECK (motivo IN ('contrasena', 'bloqueada', 'inexistente', 'inactiva')),
    ocurrido_en  timestamptz NOT NULL DEFAULT now(),
    CHECK (exito = (motivo IS NULL))
);
COMMENT ON TABLE seguridad.intento_acceso IS 'Intentos de inicio de sesión, exitosos y fallidos (#768)';
COMMENT ON COLUMN seguridad.intento_acceso.motivo IS
    'Por qué falló: contrasena (incorrecta), bloqueada (bloqueo temporal; no se revisó), inexistente (sin cuenta), inactiva (contraseña correcta, pero la cuenta está pendiente, bloqueada o de baja)';

CREATE INDEX intento_acceso_fecha_ix   ON seguridad.intento_acceso (ocurrido_en DESC);
CREATE INDEX intento_acceso_usuario_ix ON seguridad.intento_acceso (usuario_id, ocurrido_en DESC);
CREATE INDEX intento_acceso_ip_ix      ON seguridad.intento_acceso (ip, ocurrido_en DESC);

GRANT SELECT, INSERT ON seguridad.intento_acceso TO catastro_app;
