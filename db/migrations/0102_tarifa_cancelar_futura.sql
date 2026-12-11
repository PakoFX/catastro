-- #625: una versión de tarifa que todavía no entra en vigor se puede cancelar (borrar). Nadie la ha cobrado: una
-- orden solo toma tarifas vigentes. Las que ya entraron en vigor siguen sin borrarse; para dejar de cobrarlas se cierra
-- su vigencia.
CREATE OR REPLACE FUNCTION catalogo.fn_tarifa_historial() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF lower(OLD.vigencia) > (now() AT TIME ZONE 'America/Mexico_City')::date THEN
            RETURN OLD;
        END IF;
        RAISE EXCEPTION 'Las tarifas no se borran; publica una versión nueva' USING ERRCODE = 'P0007';
    END IF;
    IF NEW.monto IS DISTINCT FROM OLD.monto
       OR NEW.tipo_tramite IS DISTINCT FROM OLD.tipo_tramite
       OR NEW.concepto IS DISTINCT FROM OLD.concepto
       OR NEW.unidad_cobro IS DISTINCT FROM OLD.unidad_cobro
       OR lower(NEW.vigencia) IS DISTINCT FROM lower(OLD.vigencia) THEN
        RAISE EXCEPTION 'Tarifa inmutable: solo se cierra su vigencia' USING ERRCODE = 'P0007';
    END IF;
    RETURN NEW;
END $$;

GRANT DELETE ON catalogo.tarifa TO catastro_app;

-- La cancelación también queda en la bitácora.
DROP TRIGGER aud_tarifa ON catalogo.tarifa;
CREATE TRIGGER aud_tarifa AFTER INSERT OR UPDATE OR DELETE ON catalogo.tarifa
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('tarifa_id');
