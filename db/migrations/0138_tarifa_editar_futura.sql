-- #860: una versión de tarifa que todavía no entra en vigor se corrige en su lugar (monto y primer día), sin publicar
-- otra. Nadie la ha cobrado: una orden solo toma tarifas vigentes. La versión ya vigente o histórica sigue igual que en
-- la 0102: no se borra y solo se le cierra la vigencia. El cambio queda en la bitácora por aud_tarifa (UPDATE).
CREATE OR REPLACE FUNCTION catalogo.fn_tarifa_historial() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    hoy date := (now() AT TIME ZONE 'America/Mexico_City')::date;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF lower(OLD.vigencia) > hoy THEN
            RETURN OLD;
        END IF;
        RAISE EXCEPTION 'Las tarifas no se borran; publica una versión nueva' USING ERRCODE = 'P0007';
    END IF;
    IF NEW.tipo_tramite IS DISTINCT FROM OLD.tipo_tramite
       OR NEW.concepto IS DISTINCT FROM OLD.concepto
       OR NEW.unidad_cobro IS DISTINCT FROM OLD.unidad_cobro THEN
        RAISE EXCEPTION 'Tarifa inmutable: el trámite, el concepto y la unidad no cambian' USING ERRCODE = 'P0007';
    END IF;
    IF NEW.monto IS DISTINCT FROM OLD.monto OR lower(NEW.vigencia) IS DISTINCT FROM lower(OLD.vigencia) THEN
        -- Solo una versión programada, y sin moverla al pasado.
        IF lower(OLD.vigencia) > hoy AND lower(NEW.vigencia) >= hoy THEN
            RETURN NEW;
        END IF;
        RAISE EXCEPTION 'Tarifa inmutable: solo se cierra su vigencia' USING ERRCODE = 'P0007';
    END IF;
    RETURN NEW;
END $$;
