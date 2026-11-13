-- ERS §11.2: Idempotency-Key obligatorio en lo que cobra o emite. La primera solicitud
-- con una clave reserva la fila; al terminar guarda la respuesta y los reintentos con la
-- misma clave la reciben tal cual, sin volver a cobrar. Cada usuario ve solo sus claves.
CREATE TABLE seguridad.idempotencia (
    usuario_id  bigint      NOT NULL REFERENCES seguridad.usuario (usuario_id),
    clave       text        NOT NULL CHECK (clave ~ '^[A-Za-z0-9_-]{8,128}$'),
    huella      text        NOT NULL,             -- sha256 de ruta + cuerpo: misma clave, otra solicitud = error
    codigo      smallint,                         -- NULL = en curso
    respuesta   jsonb,
    creada      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (usuario_id, clave)
);

ALTER TABLE seguridad.idempotencia ENABLE ROW LEVEL SECURITY;
CREATE POLICY idempotencia_propia ON seguridad.idempotencia
    USING (usuario_id = seguridad.usuario_actual())
    WITH CHECK (usuario_id = seguridad.usuario_actual());

GRANT SELECT, INSERT, UPDATE, DELETE ON seguridad.idempotencia TO catastro_app;
