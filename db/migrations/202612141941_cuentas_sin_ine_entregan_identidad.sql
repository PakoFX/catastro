-- #973 (RF-CTA-13, RF-CTA-16): una cuenta ciudadana o moral cuenta como validada solo si un Gestor revisó sus
-- documentos de identidad. Antes de #913, `identidad_probada` también se ponía en true sin INE: al vincular un predio con
-- el folio de su recibo, con la primera alta o cambio de propietario autorizado, o con la consulta de la CURP (0083, 0100
-- y 0133). #913 quitó esos caminos, pero esas cuentas seguían saliendo «validada» y nunca se les pedía la INE.
--
-- 1. ciu@ y mor@ de la demo quedan validadas, como si un Gestor las hubiera revisado, para que la demo siga igual.
-- 2. Las demás cuentas CIU y MOR que se dieron por probadas sin una validación aprobada por un Gestor regresan a «sin
--    enviar» (o al estado de su validación, si ya la habían enviado): al entrar se les pide la INE.
-- El personal no cambia. Los trámites que ya tenían abiertos se pueden terminar (#913: la API deja subir documentos y
-- pagar lo que ya existía); los nuevos esperan la validación del Gestor.

INSERT INTO seguridad.validacion_identidad (usuario_id, estado, revisada_en)
SELECT u.usuario_id, 'validada', now()
  FROM seguridad.usuario u
  JOIN seguridad.rol r ON r.rol_id = u.rol_id AND r.base IN ('CIU', 'MOR')
 WHERE u.correo IN ('ciu@demo.catastro.example', 'mor@demo.catastro.example')
   AND u.identidad_probada
ON CONFLICT (usuario_id) DO UPDATE SET estado = 'validada', motivo = NULL, revisada_en = now(),
    version = seguridad.validacion_identidad.version + 1;

UPDATE seguridad.usuario u
   SET identidad_probada = false
  FROM seguridad.rol r
 WHERE r.rol_id = u.rol_id
   AND r.base IN ('CIU', 'MOR')
   AND u.identidad_probada
   AND NOT EXISTS (SELECT 1 FROM seguridad.validacion_identidad v
                    WHERE v.usuario_id = u.usuario_id AND v.estado = 'validada');
