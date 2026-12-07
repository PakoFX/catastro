-- 0051: e.firma de personal (RF-46). Prueba de posesion simulada (certificado autofirmado de prueba),
-- sin SAT/OCSP ni validez legal. Nunca se guarda la llave privada.
CREATE TABLE seguridad.efirma_personal (
    usuario_id       bigint PRIMARY KEY REFERENCES seguridad.usuario (usuario_id),
    certificado_der  bytea NOT NULL,
    huella_sha256    bytea NOT NULL UNIQUE,
    numero_serie     text,
    rfc              text,
    curp             text,
    sujeto           text,
    vigente_desde    timestamptz NOT NULL,
    vigente_hasta    timestamptz NOT NULL,
    registrado_en    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT efirma_personal_vigencia CHECK (vigente_desde < vigente_hasta)
);

CREATE TABLE seguridad.efirma_reto (
    reto_id      uuid PRIMARY KEY DEFAULT uuidv7(),
    usuario_id   bigint NOT NULL REFERENCES seguridad.usuario (usuario_id),
    sesion_id    uuid NOT NULL REFERENCES seguridad.sesion (sesion_id),
    reto         bytea NOT NULL,
    expira_en    timestamptz NOT NULL,
    consumido_en timestamptz,
    creado_en    timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX efirma_reto_pendiente_ix
    ON seguridad.efirma_reto (usuario_id, sesion_id)
    WHERE consumido_en IS NULL;

GRANT SELECT, INSERT, UPDATE, DELETE ON seguridad.efirma_personal TO catastro_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON seguridad.efirma_reto TO catastro_app;

-- La vista de usuarios del backoffice expone si tiene e.firma registrada (sin exponer el certificado).
CREATE OR REPLACE VIEW seguridad.v_usuario_admin AS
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
       u.bloqueado_hasta,
       EXISTS (SELECT 1 FROM seguridad.efirma_personal e WHERE e.usuario_id = u.usuario_id) AS tiene_efirma
  FROM seguridad.usuario u
  JOIN seguridad.rol r USING (rol_id)
  JOIN padron.persona p USING (persona_id);

GRANT SELECT ON seguridad.v_usuario_admin TO catastro_app;
