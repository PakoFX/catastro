-- #767: los avisos «Ya tienes una cuenta» e «Intentaron crear otra cuenta con tu CURP» salían en cada registro con un
-- correo o una CURP ajenos. Aquí queda cuándo salió el último, para mandar uno cada 15 minutos por cuenta.
ALTER TABLE seguridad.usuario ADD COLUMN aviso_registro_en timestamptz;
COMMENT ON COLUMN seguridad.usuario.aviso_registro_en IS 'Último aviso por un registro con su correo o su CURP (#767)';
