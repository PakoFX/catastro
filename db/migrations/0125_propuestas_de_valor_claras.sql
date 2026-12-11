-- Zonas y valores: el Director ve contra qué decide y «Predios que cambian» cuenta solo los que cambian.

-- 1) Un servicio solo cambia los predios cuyo tramo hoy no lo tiene como se propone. Antes se contaban todos los predios de
--    la colonia aunque casi todos sus tramos ya lo tuvieran.
CREATE OR REPLACE FUNCTION catalogo.impacto_propuesta(p_tipo text, p_datos jsonb) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE p_tipo
        WHEN 'suelo' THEN (SELECT count(p.predio_id)::int FROM cartografia.colonia c
                             LEFT JOIN cartografia.tramo_calle t USING (colonia_id)
                             LEFT JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE c.colonia_id = (p_datos ->> 'colonia_id')::bigint GROUP BY c.colonia_id)
        WHEN 'servicio' THEN (SELECT count(p.predio_id)::int FROM cartografia.tramo_calle t
                             JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
                              AND coalesce((SELECT s.disponible FROM cartografia.servicio_tramo s
                                             WHERE s.tramo_id = t.tramo_id AND s.servicio = (p_datos ->> 'servicio')::catalogo.servicio
                                             ORDER BY s.fecha DESC LIMIT 1), false)
                                  IS DISTINCT FROM coalesce((p_datos ->> 'disponible')::boolean, true))
        WHEN 'construccion' THEN (SELECT count(DISTINCT x.predio_id)::int FROM catalogo.tipologia_construccion tc
                             LEFT JOIN cartografia.construccion x ON x.tipologia_id = tc.tipologia_id AND x.vigente
                            WHERE tc.tipologia_id = (p_datos ->> 'tipologia_id')::smallint GROUP BY tc.tipologia_id)
        WHEN 'zona' THEN (SELECT count(p.predio_id)::int FROM cartografia.region r
                             LEFT JOIN cartografia.manzana z USING (region_id)
                             LEFT JOIN cartografia.predio p ON p.manzana_id = z.manzana_id AND p.estado <> 'baja'
                            WHERE r.region_id = (p_datos ->> 'region_id')::bigint GROUP BY r.region_id)
        WHEN 'manzana' THEN (SELECT 0 FROM cartografia.region WHERE region_id = (p_datos ->> 'region_id')::bigint)
    END
$$;

-- 2) Lo que rige hoy para lo que se propone, en palabras: el Director compara antes de aprobar. NULL en una manzana nueva.
CREATE FUNCTION catalogo.valor_actual_propuesta(p_tipo text, p_datos jsonb) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE p_tipo
        WHEN 'suelo' THEN (
            SELECT CASE WHEN min(v.valor_m2) = max(v.valor_m2) THEN '$' || to_char(min(v.valor_m2), 'FM999,999,990.00') || ' por m²'
                        ELSE 'de ' || '$' || to_char(min(v.valor_m2), 'FM999,999,990.00') || ' a ' || '$' || to_char(max(v.valor_m2), 'FM999,999,990.00') || ' por m²' END
              FROM cartografia.tramo_calle t JOIN cartografia.valor_suelo v USING (tramo_id)
             WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint AND v.vigencia @> catalogo.hoy()
            HAVING count(*) > 0)
        WHEN 'construccion' THEN (
            SELECT '$' || to_char(v.valor_m2, 'FM999,999,990.00') || ' por m²' FROM catalogo.valor_construccion v
             WHERE v.tipologia_id = (p_datos ->> 'tipologia_id')::smallint AND v.vigencia @> catalogo.hoy())
        WHEN 'zona' THEN (SELECT 'zona ' || r.tipo_zona::text FROM cartografia.region r WHERE r.region_id = (p_datos ->> 'region_id')::bigint)
        WHEN 'servicio' THEN (
            SELECT format('%s de %s tramos con el servicio', count(*) FILTER (WHERE x.disponible), count(*))
              FROM cartografia.tramo_calle t
              LEFT JOIN LATERAL (SELECT s.disponible FROM cartografia.servicio_tramo s
                                  WHERE s.tramo_id = t.tramo_id AND s.servicio = (p_datos ->> 'servicio')::catalogo.servicio
                                  ORDER BY s.fecha DESC LIMIT 1) x ON true
             WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
            HAVING count(*) > 0)
    END
$$;
REVOKE EXECUTE ON FUNCTION catalogo.valor_actual_propuesta(text, jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION catalogo.valor_actual_propuesta(text, jsonb) TO catastro_app;

-- Las propuestas que esperan al Director se cuentan otra vez con la regla nueva.
UPDATE catalogo.propuesta_valor
   SET afectados = coalesce(catalogo.impacto_propuesta(tipo, datos), 0)
 WHERE tipo = 'servicio' AND estado = 'por_autorizar';
