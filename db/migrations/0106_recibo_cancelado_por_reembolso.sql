-- #643: un cargo devuelto desde Openpay (no desde el sistema) cancela su recibo al conciliarse. Esa cancelación no la
-- hace ninguna persona: el motivo sigue siendo obligatorio, quien la hizo ya no. La bitácora conserva el cambio.
ALTER TABLE pagos.recibo_oficial
    DROP CONSTRAINT cancelacion_justificada,
    ADD CONSTRAINT cancelacion_justificada CHECK (cancelado_en IS NULL OR motivo_cancelacion IS NOT NULL);
