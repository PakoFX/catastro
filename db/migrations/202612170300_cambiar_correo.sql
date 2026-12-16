-- RF-CTA-17. Solo el correo confirmado es único. El pendiente no aparta la dirección.
-- Si se revierte la API, quedan la columna y el propósito, que la versión anterior no usa.
ALTER TABLE seguridad.usuario ADD COLUMN correo_pendiente citext;

ALTER TABLE seguridad.token_un_uso DROP CONSTRAINT token_un_uso_proposito_check;
ALTER TABLE seguridad.token_un_uso ADD CONSTRAINT token_un_uso_proposito_check
    CHECK (proposito IN ('verificar_correo', 'recuperar_password', 'reactivar_cuenta', 'subir_identidad', 'cambiar_correo'));
