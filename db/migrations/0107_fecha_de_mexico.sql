-- #640 (RF-MOV-02): la base corre en UTC y `current_date` cambia de día a las 18:00 de Coatzacoalcos. El último día
-- del plazo de oposición terminaba seis horas antes y los cambios de propietario quedaban con la fecha de mañana.
-- «Hoy» es el día en México, igual que IReloj.Hoy() en la API. Sin SET search_path para que Postgres la integre en la
-- consulta y los índices se sigan usando.
CREATE FUNCTION catalogo.hoy(p_momento timestamptz DEFAULT now()) RETURNS date
LANGUAGE sql STABLE PARALLEL SAFE AS $$ SELECT (p_momento AT TIME ZONE 'America/Mexico_City')::date $$;
GRANT EXECUTE ON FUNCTION catalogo.hoy(timestamptz) TO PUBLIC;

ALTER TABLE padron.propietario_predio ALTER COLUMN vigencia SET DEFAULT daterange(catalogo.hoy(), NULL);
ALTER TABLE padron.contrato_servicio ALTER COLUMN vigencia SET DEFAULT daterange(catalogo.hoy(), NULL);
ALTER TABLE cartografia.region ALTER COLUMN vigencia SET DEFAULT daterange(catalogo.hoy(), NULL);

-- Las funciones y vistas quedan iguales; solo cambia la fecha.
DO $$
DECLARE
    f regprocedure;
    v regclass;
BEGIN
    FOREACH f IN ARRAY ARRAY['tramites.oponerse(text,text)', 'tramites.oponerse_en_ventanilla(text,text,text)']::regprocedure[] LOOP
        EXECUTE replace(pg_get_functiondef(f), 'current_date', 'catalogo.hoy()');
    END LOOP;
    FOREACH v IN ARRAY ARRAY['cartografia.v_predio_ficha', 'tramites.v_bandeja']::regclass[] LOOP
        EXECUTE format('CREATE OR REPLACE VIEW %s WITH (security_invoker = true) AS ', v)
             || replace(pg_get_viewdef(v), 'CURRENT_DATE', 'catalogo.hoy()');
    END LOOP;
END $$;
