-- #700 (RF-MOV-03). En la demostración, el 8 % de los pares de vecinos en la cartografía de INEGI
-- quedan separados entre 10 cm y 1 m. La fusión cierra esos huecos hasta 1 m en UTM 15N.
-- Para revertir, restablecer union_predios de 0113 con buffers de ±0.0501 m.
-- Las uniones ya guardadas no cambian.

CREATE OR REPLACE FUNCTION cartografia.union_predios(p_predios bigint[]) RETURNS geometry
LANGUAGE sql STABLE AS $$
    WITH u AS MATERIALIZED (
        SELECT ST_Union(p.geom) AS g,
               CASE WHEN count(p.manzana_id) = count(*) AND min(p.manzana_id) = max(p.manzana_id)
                    THEN min(p.manzana_id) END AS manzana_id
          FROM cartografia.predio p WHERE p.predio_id = ANY (p_predios)
    ), relleno AS MATERIALIZED (
        -- El cierre deja residuos de redondeo en todos los linderos: se quitan los de menos de 0.2 mm de ancho, y el
        -- hueco se ensancha 0.1 mm para que se una a los predios en vez de solo tocarlos.
        SELECT ST_Transform(ST_Buffer(ST_Buffer(ST_Difference(
                   ST_Buffer(ST_Buffer(m.g, 0.5001, 'join=mitre'), -0.5001, 'join=mitre'), m.g),
                   -0.0001, 'join=mitre'), 0.0002, 'join=mitre'), 4326) AS g
          FROM (SELECT ST_Transform(u.g, 32615) AS g FROM u) m
    ), cerrada AS MATERIALIZED (
        SELECT u.manzana_id, CASE WHEN ST_IsEmpty(r.g) THEN u.g ELSE ST_Union(u.g, r.g) END AS g
          FROM u, relleno r
    ), limitada AS MATERIALIZED (
        -- El cierre también rellena muescas que dan a la calle. Recortar solo si hay una manzana común.
        SELECT CASE WHEN z.geom IS NULL THEN c.g
                    ELSE ST_CollectionExtract(ST_Intersection(c.g, z.geom), 3) END AS g
          FROM cerrada c LEFT JOIN cartografia.manzana z USING (manzana_id)
    )
    SELECT coalesce(ST_Difference(c.g, (
               SELECT ST_Union(v.geom) FROM cartografia.predio v
                WHERE v.predio_id <> ALL (p_predios) AND v.estado <> 'baja' AND v.nivel = '00'
                  AND v.geom && c.g AND ST_Relate(v.geom, c.g, '2********'))), c.g)
      FROM limitada c
$$;
GRANT EXECUTE ON FUNCTION cartografia.union_predios(bigint[]) TO catastro_app;

-- Misma definición que en 0113. La colindancia se determina con la unión anterior.
CREATE OR REPLACE FUNCTION cartografia.motivo_no_movimiento(p_tipo text, p_predios bigint[])
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN p_tipo = 'fusion' AND count(*) < 2 THEN 'Elige al menos dos predios para fusionar'
        WHEN p_tipo = 'subdivision' AND count(*) <> 1 THEN 'Se subdivide un predio a la vez'
        WHEN p_tipo = 'baja' AND count(*) <> 1 THEN 'Se da de baja un predio a la vez'
        WHEN count(*) <> cardinality(p_predios) OR bool_or(p.estado <> 'activo')
            THEN 'Todos los predios deben estar activos'
        WHEN tramites.cambio_en_curso(p_predios) THEN 'Hay un cambio de propietario en curso'
        WHEN p_tipo <> 'baja' AND bool_or(p.geom IS NULL) THEN 'Todos los predios deben estar trazados'
        WHEN p_tipo = 'fusion' AND count(DISTINCT p.manzana_id) > 1 THEN 'Los predios deben estar en la misma manzana'
        WHEN p_tipo = 'fusion'
         AND ST_NumGeometries(cartografia.union_predios(p_predios)) > 1
            THEN 'Los predios no colindan'
        WHEN p_tipo = 'fusion' AND count(DISTINCT (
                SELECT string_agg(pp.persona_id || ':' || pp.porcentaje, ',' ORDER BY pp.persona_id)
                  FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))) > 1
            THEN 'Los predios deben tener los mismos propietarios'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h
                      WHERE h.predio_id = ANY (p_predios) AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo))
            THEN 'Hay predial pendiente; ponte al corriente antes del movimiento'
    END
      FROM cartografia.predio p
     WHERE p.predio_id = ANY (p_predios)
$$;
