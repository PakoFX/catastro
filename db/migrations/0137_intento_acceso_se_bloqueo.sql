-- RF-CTA-06: el intento fallido que bloquea la cuenta (contraseña o código del segundo factor) queda como «se_bloqueo»,
-- para que el Administrador vea en «Accesos» cuándo y desde dónde se bloqueó, sin leer el JSON de la bitácora.
ALTER TABLE seguridad.intento_acceso DROP CONSTRAINT intento_acceso_motivo_check;
ALTER TABLE seguridad.intento_acceso ADD CONSTRAINT intento_acceso_motivo_check
    CHECK (motivo IN ('contrasena', 'bloqueada', 'inexistente', 'inactiva', 'se_bloqueo'));
COMMENT ON COLUMN seguridad.intento_acceso.motivo IS
    'Por qué falló: contrasena (incorrecta), bloqueada (bloqueo temporal; no se revisó), inexistente (sin cuenta), inactiva (contraseña correcta, pero la cuenta está pendiente, bloqueada o de baja), se_bloqueo (contraseña o código del segundo factor equivocado que bloqueó la cuenta)';
