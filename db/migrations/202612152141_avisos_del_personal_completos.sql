-- #1093: la campana del personal avisa también cuando el Director autoriza o devuelve los cobros que propuso un
-- Gestor. La orden no guardaba cuándo se decidió: aquí queda `decidida_en`, que la pone la base al salir de
-- «por autorizar» (autorizada, devuelta o cancelada con el trámite), sin depender de la API.
--
-- Si se revierte: DROP TRIGGER orden_decidida ON pagos.orden_pago; DROP FUNCTION pagos.fn_orden_decidida();
-- ALTER TABLE pagos.orden_pago DROP COLUMN decidida_en. Se pierde solo la hora de las decisiones.
ALTER TABLE pagos.orden_pago ADD COLUMN decidida_en timestamptz;

CREATE FUNCTION pagos.fn_orden_decidida() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, public AS $$
BEGIN
    IF OLD.estado = 'por_autorizar' AND NEW.estado <> 'por_autorizar' THEN
        NEW.decidida_en := now();
    ELSE
        NEW.decidida_en := OLD.decidida_en;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER orden_decidida BEFORE UPDATE ON pagos.orden_pago FOR EACH ROW EXECUTE FUNCTION pagos.fn_orden_decidida();
