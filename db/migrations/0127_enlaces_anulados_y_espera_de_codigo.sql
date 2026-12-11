-- #772: un enlace nuevo anula los anteriores del mismo propósito y cuenta, y los códigos de recuperación se espacian.
ALTER TABLE seguridad.token_un_uso
    ADD COLUMN anulado_en        timestamptz,   -- se pidió otro enlace del mismo propósito: este ya no sirve
    ADD COLUMN codigo_enviado_en timestamptz;   -- último código mandado con este enlace (RF-CTA-11)
COMMENT ON COLUMN seguridad.token_un_uso.anulado_en IS 'Cuándo lo anuló un enlace nuevo del mismo propósito y cuenta (#772)';
COMMENT ON COLUMN seguridad.token_un_uso.codigo_enviado_en IS 'Último envío de código con este enlace; entre envíos se espera 60 s (#772)';
