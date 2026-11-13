-- =====================================================================
-- 0004 · Registro de solicitudes HTTP (auditoría de acceso)
--
-- Complementa a auditoria.bitacora:
--   * bitacora            -> QUÉ cambió en los datos (trigger, hash encadenado)
--   * registro_solicitud  -> QUIÉN pidió QUÉ y CUÁNDO (middleware de la API)
-- Se unen por request_id: la API fija app.request_id en la transacción.
--
-- Solo identificadores, nunca contenido: sin cuerpo, sin query string
-- (puede traer CURP o correo), ruta como patrón (/predios/{uuid}).
-- =====================================================================

CREATE TABLE auditoria.registro_solicitud (
    registro_id    uuid PRIMARY KEY DEFAULT uuidv7(),
    request_id     uuid NOT NULL,
    usuario_id     bigint,                                  -- sin FK: el registro sobrevive a todo
    rol            text,
    metodo         text NOT NULL,
    ruta           text NOT NULL,                           -- patrón de la ruta, no la URL real
    estado         smallint NOT NULL CHECK (estado BETWEEN 100 AND 599),
    duracion_ms    integer NOT NULL CHECK (duracion_ms >= 0),
    ip             inet,
    agente_usuario text,
    ocurrido_en    timestamptz NOT NULL
);

-- BRIN: la tabla crece en orden de tiempo y se consulta por rangos de fechas.
CREATE INDEX registro_ocurrido_brin ON auditoria.registro_solicitud USING brin (ocurrido_en);
CREATE INDEX registro_usuario_ix    ON auditoria.registro_solicitud (usuario_id, ocurrido_en) WHERE usuario_id IS NOT NULL;
CREATE INDEX registro_request_ix    ON auditoria.registro_solicitud (request_id);

CREATE TRIGGER registro_append_only BEFORE UPDATE OR DELETE ON auditoria.registro_solicitud
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_bitacora_append_only();

-- La bitácora de datos guarda también el request_id que originó el cambio.
ALTER TABLE auditoria.bitacora ADD COLUMN request_id uuid;
CREATE INDEX bitacora_request_ix ON auditoria.bitacora (request_id) WHERE request_id IS NOT NULL;

CREATE OR REPLACE FUNCTION auditoria.fn_auditar() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
BEGIN
    INSERT INTO auditoria.bitacora (usuario_id, request_id, accion, entidad, entidad_id, valor_anterior, valor_nuevo, hash)
    VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
            nullif(current_setting('app.request_id', true), '')::uuid,
            TG_OP, TG_TABLE_SCHEMA || '.' || TG_TABLE_NAME,
            coalesce(to_jsonb(NEW), to_jsonb(OLD)) ->> TG_ARGV[0],
            CASE WHEN TG_OP <> 'INSERT' THEN to_jsonb(OLD) - 'geom' END,
            CASE WHEN TG_OP <> 'DELETE' THEN to_jsonb(NEW) - 'geom' END,
            '\x00'::bytea);
    RETURN coalesce(NEW, OLD);
END $$;
