-- =====================================================================
-- 0049 · El adeudo de la ficha se refresca al empezar cada bimestre (RF-PAG-09)
-- padron.mv_adeudo_predio solo se refrescaba al pagar o al cargar el lote
-- de Tesorería. Con la prescripción (0048) un bimestre deja de cobrarse al
-- cambiar de bimestre aunque nadie pague: sin refresco, la ficha y «mis
-- predios» seguían mostrando ese saldo. Como la conciliación (0017), el
-- trabajo se agenda solo: cada corrida de refrescar_adeudos agenda la del
-- siguiente bimestre.
-- =====================================================================

-- Inicio del siguiente bimestre a las 00:05 en Coatzacoalcos (UTC−6, sin horario de verano desde 2022).
CREATE FUNCTION padron.siguiente_bimestre(p_ahora timestamptz DEFAULT now())
RETURNS timestamptz LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT (make_date(extract(year FROM l)::int, (extract(month FROM l)::int - 1) / 2 * 2 + 1, 1)
            + interval '2 months 5 minutes') AT TIME ZONE 'America/Mexico_City'
      FROM (SELECT p_ahora AT TIME ZONE 'America/Mexico_City' AS l) x
$$;

-- Deja agendado el refresco del siguiente bimestre, si no hay uno ya. Lo llama cada refresco (también el de un pago).
CREATE FUNCTION padron.agendar_refresco_adeudos() RETURNS void LANGUAGE sql AS $$
    INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en)
    SELECT 'refrescar_adeudos', '{"tipo": "refrescar_adeudos"}', padron.siguiente_bimestre()
     WHERE NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo
                        WHERE tipo = 'refrescar_adeudos' AND terminado_en IS NULL AND ejecutar_en > now())
$$;
GRANT EXECUTE ON FUNCTION padron.siguiente_bimestre(timestamptz), padron.agendar_refresco_adeudos() TO catastro_app;

-- Primera corrida; después cada una agenda la siguiente.
SELECT padron.agendar_refresco_adeudos();
