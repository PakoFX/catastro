-- #966: el registro pide la INE. La cuenta se crea con JSON y la respuesta trae un token de un solo uso (60 min) con
-- el que la web sube la INE enseguida, sin sesión. `token_un_uso` acepta el propósito `subir_identidad`.

ALTER TABLE seguridad.token_un_uso DROP CONSTRAINT token_un_uso_proposito_check;
ALTER TABLE seguridad.token_un_uso ADD CONSTRAINT token_un_uso_proposito_check
    CHECK (proposito IN ('verificar_correo', 'recuperar_password', 'reactivar_cuenta', 'subir_identidad'));
