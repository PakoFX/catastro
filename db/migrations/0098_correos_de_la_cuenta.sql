-- =====================================================================
-- #598: el Administrador ve los correos que se le mandaron a una cuenta.
-- Se buscan en la cola por la dirección de destino (solo el asunto: el
-- cuerpo lleva enlaces y códigos); este índice evita recorrer toda la cola.
-- =====================================================================

CREATE INDEX cola_trabajo_correo_para_ix
    ON auditoria.cola_trabajo (lower(payload->>'para'), trabajo_id DESC)
    WHERE tipo = 'enviar_correo';
