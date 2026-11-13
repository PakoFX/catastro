-- =====================================================================
-- 0007 · Administración de la cola de trabajos y bandeja del webhook
--
-- * Un trabajo agotado (intentos >= max_intentos) es "fallido" (dead letter).
--   El administrador lo reintenta (intentos = 0) o lo descarta con motivo.
--   Descartar lo da por terminado: el worker no lo vuelve a tomar.
-- * Estado derivado en UNA sola vista (auditoria.v_trabajo) y sin payload:
--   el payload trae correos y otros datos personales.
-- * Reintentos y descartes van a la bitácora (sin payload). Los cambios del
--   worker no: serían miles de renglones sin valor de auditoría.
-- * La cola no lleva RLS: el worker no tiene usuario y la API filtra por el
--   permiso trabajo:administrar:todos (GRANT de 0005 sigue aplicando).
-- =====================================================================

ALTER TABLE auditoria.cola_trabajo
    ADD COLUMN descartado_en   timestamptz,
    ADD COLUMN descartado_por  bigint REFERENCES seguridad.usuario,
    ADD COLUMN motivo_descarte text,
    ADD CONSTRAINT descarte_justificado CHECK (
        descartado_en IS NULL
        OR (descartado_por IS NOT NULL AND terminado_en IS NOT NULL
            AND length(btrim(coalesce(motivo_descarte, ''))) > 0));

-- Orden de las reglas: un trabajo en su último intento sigue "en_curso"
-- mientras tenga el candado; si el proceso muere, al vencer queda "fallido".
CREATE VIEW auditoria.v_trabajo WITH (security_invoker = true) AS
SELECT trabajo_id,
       tipo,
       CASE
           WHEN descartado_en IS NOT NULL    THEN 'descartado'
           WHEN terminado_en IS NOT NULL     THEN 'terminado'
           WHEN bloqueado_hasta > now()      THEN 'en_curso'
           WHEN intentos >= max_intentos     THEN 'fallido'
           ELSE 'pendiente'
       END AS estado,
       intentos,
       max_intentos,
       ejecutar_en,
       terminado_en,
       ultimo_error,
       descartado_en,
       motivo_descarte
  FROM auditoria.cola_trabajo;

GRANT SELECT ON auditoria.v_trabajo TO catastro_app;

CREATE INDEX cola_fallidos_ix ON auditoria.cola_trabajo (trabajo_id)
    WHERE terminado_en IS NULL AND intentos >= max_intentos;

-- Bitácora de las acciones manuales del administrador.
CREATE FUNCTION auditoria.fn_auditar_trabajo() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
BEGIN
    INSERT INTO auditoria.bitacora (usuario_id, request_id, accion, entidad, entidad_id, valor_anterior, valor_nuevo, hash)
    VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
            nullif(current_setting('app.request_id', true), '')::uuid,
            CASE WHEN NEW.descartado_en IS NOT NULL THEN 'DESCARTAR' ELSE 'REINTENTAR' END,
            'auditoria.cola_trabajo', NEW.trabajo_id::text,
            to_jsonb(OLD) - 'payload', to_jsonb(NEW) - 'payload',
            '\x00'::bytea);
    RETURN NEW;
END $$;

CREATE TRIGGER aud_trabajo_manual AFTER UPDATE ON auditoria.cola_trabajo
    FOR EACH ROW
    WHEN (NEW.intentos < OLD.intentos OR NEW.descartado_en IS DISTINCT FROM OLD.descartado_en)
    EXECUTE FUNCTION auditoria.fn_auditar_trabajo();

-- Bandeja del webhook: el worker cierra los eventos por openpay_id; la
-- pantalla de administración los lista del más reciente al más viejo.
CREATE INDEX webhook_openpay_ix  ON pagos.webhook_evento (openpay_id) WHERE procesado_en IS NULL;
CREATE INDEX webhook_recibido_ix ON pagos.webhook_evento (recibido_en DESC);

-- Permisos nuevos. ADM administra la cola (no es permiso de trámites: la
-- separación de funciones de 0006 no aplica). Caja concilia pagos: ve la bandeja.
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('trabajo:administrar:todos', 'Ver, reintentar y descartar trabajos de la cola'),
    ('webhook:leer:todos',        'Consultar la bandeja de webhooks de Openpay');

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES
    ('ADM', 'trabajo:administrar:todos'),
    ('ADM', 'webhook:leer:todos'),
    ('CAJ', 'webhook:leer:todos')
  ) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave;
