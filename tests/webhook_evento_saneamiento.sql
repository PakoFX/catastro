-- Ejecutar con psql en una base desechable vacía llamada catastro_webhook_saneamiento,
-- con la definición de pagos.webhook_evento de 0001_schema.sql.
\set ON_ERROR_STOP on
BEGIN;

DO $$
BEGIN
    IF current_database() <> 'catastro_webhook_saneamiento'
        OR EXISTS (SELECT 1 FROM pagos.webhook_evento) THEN
        RAISE EXCEPTION 'La prueba requiere su propia base con la bandeja vacía.';
    END IF;
END $$;

CREATE TEMP TABLE casos (
    tipo text NOT NULL,
    openpay_id text NOT NULL,
    original jsonb NOT NULL,
    esperado jsonb NOT NULL,
    procesado_en timestamptz,
    error text,
    PRIMARY KEY (tipo, openpay_id)
);

INSERT INTO casos VALUES
    ('charge.succeeded', 'cargoCompleto',
     '{"type":"charge.succeeded","transaction":{"id":"cargoCompleto","status":"completed","amount":188.00,"order_id":"OP-demo_1"},"extra":"ignorar"}',
     '{"status":"completed","amount":188,"order_id":"OP-demo_1"}', '2026-12-09 12:02:00+00', NULL),
    ('charge.updated', 'cargoPendiente',
     '{"type":"charge.updated","transaction":{"id":"cargoPendiente","status":"in_progress","amount":0,"order_id":"OP-demo-2"}}',
     '{"status":"in_progress","amount":0,"order_id":"OP-demo-2"}', NULL, NULL),
    ('charge.succeeded', 'cargoTarjeta',
     '{"type":"charge.succeeded","transaction":{"id":"cargoTarjeta","status":"completed","amount":350,"order_id":"PRB-demo","card":{"card_number":"NUMERO-FICTICIO","holder_name":"Titular ficticio","expiration_year":"00"},"customer":{"email":"nadie@example.invalid"},"authorization":"ficticia"}}',
     '{"status":"completed","amount":350,"order_id":"PRB-demo"}', '2026-12-09 12:03:00+00', 'importe no coincide'),
    ('payout.succeeded', 'sinTransaccion',
     '{"type":"payout.succeeded","payout":{"id":"sinTransaccion"},"amount":100}',
     '{}', NULL, NULL),
    ('charge.failed', 'opcionalesAusentes',
     '{"type":"charge.failed","transaction":{"id":"opcionalesAusentes","status":"failed"}}',
     '{"status":"failed"}', '2026-12-09 12:04:00+00', 'pago desconocido'),
    ('verification', 'codigoDemo',
     '{"type":"verification","verification_code":"codigoDemo","transaction":{"status":"completed","amount":12}}',
     '{}', '2026-12-09 12:05:00+00', NULL),
    ('verification', 'codigoYaVacio', '{}', '{}', '2026-12-09 12:06:00+00', NULL),
    ('charge.succeeded', 'yaSaneado',
     '{"status":"completed","amount":12.50,"order_id":"OP-4"}',
     '{"status":"completed","amount":12.50,"order_id":"OP-4"}', NULL, NULL),
    ('charge.updated', 'valoresInvalidos',
     '{"type":"charge.updated","transaction":{"status":"desconocido","amount":{"otro":"texto"},"order_id":"persona@example.invalid"}}',
     '{}', NULL, NULL),
    ('charge.updated', 'transaccionInvalida',
     '{"type":"charge.updated","transaction":[],"status":"completed","amount":100}',
     '{}', NULL, NULL),
    ('charge.updated', 'importeFueraDeRango',
     '{"transaction":{"status":"charge_pending","amount":79228162514264337593543950336,"order_id":12}}',
     '{"status":"charge_pending"}', NULL, NULL),
    ('charge.updated', 'cuerpoInesperado', '["ignorar"]', '{}', NULL, NULL);

INSERT INTO pagos.webhook_evento (tipo, openpay_id, cuerpo, recibido_en, procesado_en, error)
SELECT tipo, openpay_id, original, TIMESTAMPTZ '2026-12-09 12:00:00+00', procesado_en, error
FROM casos;

-- Un reenvío del mismo tipo y cargo conserva el evento original.
INSERT INTO pagos.webhook_evento (tipo, openpay_id, cuerpo)
VALUES ('charge.succeeded', 'cargoCompleto', '{"transaction":{"status":"failed","amount":1}}')
ON CONFLICT (tipo, openpay_id) DO NOTHING;

CREATE TEMP TABLE antes AS
SELECT webhook_id, tipo, openpay_id, recibido_en, procesado_en, error
FROM pagos.webhook_evento;

\ir ../db/migrations/0065_sanear_webhooks_openpay.sql

DO $$
BEGIN
    IF (SELECT count(*) FROM pagos.webhook_evento) <> (SELECT count(*) FROM casos)
        OR EXISTS (
            SELECT 1 FROM antes AS a FULL JOIN pagos.webhook_evento AS e USING (webhook_id)
            WHERE (a.tipo, a.openpay_id, a.recibido_en, a.procesado_en, a.error)
               IS DISTINCT FROM (e.tipo, e.openpay_id, e.recibido_en, e.procesado_en, e.error)
        ) THEN
        RAISE EXCEPTION 'Cambió la cantidad de filas o sus metadatos.';
    END IF;
    IF EXISTS (
        SELECT 1 FROM casos AS c JOIN pagos.webhook_evento AS e USING (tipo, openpay_id)
        WHERE c.esperado IS DISTINCT FROM e.cuerpo
    ) THEN
        RAISE EXCEPTION 'El JSON saneado no contiene exactamente los campos esperados.';
    END IF;
END $$;

CREATE TEMP TABLE primera_aplicacion AS
SELECT webhook_id, cuerpo, ctid AS version_fila FROM pagos.webhook_evento;

\ir ../db/migrations/0065_sanear_webhooks_openpay.sql

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM primera_aplicacion AS p FULL JOIN pagos.webhook_evento AS e USING (webhook_id)
        WHERE (p.cuerpo, p.version_fila) IS DISTINCT FROM (e.cuerpo, e.ctid)
    ) THEN
        RAISE EXCEPTION 'La segunda ejecución cambió o reescribió una fila.';
    END IF;
END $$;

SELECT count(*) AS casos_verificados FROM pagos.webhook_evento;
ROLLBACK;
