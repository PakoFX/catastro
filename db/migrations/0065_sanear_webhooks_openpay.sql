-- JES-1 (#241). Conserva la bandeja y sus claves. Solo reduce el JSON a los datos
-- de auditoría que guarda DatosCargoWebhook. El webhook histórico envolvía el cargo
-- en "transaction"; las notificaciones nuevas ya guardan los campos en la raíz.
WITH fuentes AS (
    SELECT webhook_id, CASE
        WHEN tipo = 'verification' THEN '{}'::jsonb
        WHEN jsonb_typeof(cuerpo -> 'transaction') = 'object' THEN cuerpo -> 'transaction'
        WHEN jsonb_typeof(cuerpo) = 'object' AND NOT (cuerpo ?| ARRAY['type', 'transaction']) THEN cuerpo
        ELSE '{}'::jsonb
    END AS cargo
    FROM pagos.webhook_evento
), saneados AS (
    SELECT webhook_id, jsonb_strip_nulls(jsonb_build_object(
        'status', CASE WHEN (cargo ->> 'status') COLLATE "C" IN (
            'in_progress', 'charge_pending', 'completed', 'failed', 'cancelled', 'refunded')
            THEN cargo -> 'status' END,
        'amount', CASE WHEN jsonb_typeof(cargo -> 'amount') = 'number' THEN
            CASE WHEN (cargo -> 'amount')::numeric BETWEEN 0 AND 79228162514264337593543950335
                THEN cargo -> 'amount' END
        END,
        'order_id', CASE WHEN jsonb_typeof(cargo -> 'order_id') = 'string'
            AND (cargo ->> 'order_id') COLLATE "C" ~ '^[A-Za-z0-9_-]{1,100}$'
            THEN cargo -> 'order_id' END
    )) AS cuerpo
    FROM fuentes
)
UPDATE pagos.webhook_evento AS evento
   SET cuerpo = saneados.cuerpo
  FROM saneados
 WHERE evento.webhook_id = saneados.webhook_id
   AND evento.cuerpo IS DISTINCT FROM saneados.cuerpo;
