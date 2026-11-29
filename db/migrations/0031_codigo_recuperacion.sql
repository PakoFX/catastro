-- RF-CTA-11: código de 6 dígitos por correo para usar el enlace de recuperación. El código nunca sustituye
-- al enlace; se guarda como sha256(token:código). Máximo 3 envíos y 5 intentos por enlace, aunque se reenvíe.
ALTER TABLE seguridad.token_un_uso
    ADD COLUMN codigo_hash bytea,
    ADD COLUMN codigo_envios smallint NOT NULL DEFAULT 0 CHECK (codigo_envios BETWEEN 0 AND 3),
    ADD COLUMN codigo_intentos smallint NOT NULL DEFAULT 0 CHECK (codigo_intentos BETWEEN 0 AND 5);
