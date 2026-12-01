-- =====================================================================
-- 0037 · Cuenta de quien ya está en el padrón (RF-CTA-13, RF-VIN-05)
--
-- Una CURP o un RFC no prueban quién es: la cuenta se crea sobre la persona
-- del padrón sin cambiarle datos, pero no ve sus predios ni se opone a
-- cambios hasta probarlo con el folio de un recibo suyo.
-- =====================================================================
ALTER TABLE seguridad.usuario ADD COLUMN identidad_probada boolean NOT NULL DEFAULT true;

-- La persona de la cuenta, solo si ya probó quién es.
CREATE FUNCTION seguridad.dueno_actual() RETURNS bigint LANGUAGE sql STABLE AS $$
    SELECT persona_id FROM seguridad.usuario
     WHERE usuario_id = nullif(current_setting('app.usuario_id', true), '')::bigint AND identidad_probada
$$;

ALTER POLICY predio_ciudadano ON cartografia.predio
    USING (seguridad.rol_actual() IN ('CIU', 'MOR') AND EXISTS (
        SELECT 1 FROM padron.propietario_predio pp
         WHERE pp.predio_id = predio.predio_id
           AND pp.persona_id = seguridad.dueno_actual()
           AND upper_inf(pp.vigencia)));

DO $$
DECLARE
    f regprocedure;
BEGIN
    FOREACH f IN ARRAY ARRAY['tramites.oponerse(text,text)', 'tramites.oposiciones_pendientes()',
                             'tramites.predio_para_cambio(text,text)']::regprocedure[] LOOP
        EXECUTE replace(pg_get_functiondef(f), 'pp.persona_id = seguridad.persona_actual()', 'pp.persona_id = seguridad.dueno_actual()');
    END LOOP;
END $$;
