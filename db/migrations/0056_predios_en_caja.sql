-- 0056: las consultas por ubicación sobre cartografia.predio vuelven a usar el índice espacial con RLS.
-- Con RLS, PostgreSQL evalúa las políticas antes que los filtros que no son LEAKPROOF, y el `&&` de PostGIS
-- no lo es: cada tesela recorría los 184 mil predios (Seq Scan, ~250 ms aunque saliera vacía).
-- predios_en_caja usa el índice GiST como dueño de la tabla y devuelve solo predio_id internos; la consulta
-- de quien llama se une por predio_id (int8eq sí es LEAKPROOF, usa predio_pkey) y RLS se sigue
-- aplicando a cada fila.
-- Riesgo aceptado: predios_en_caja no aplica RLS, así que quien ejecute SQL como catastro_app puede ver qué
-- predio_id caen en una caja (solo ids, sin datos). La API no la expone ni arma SQL con texto del usuario;
-- aplicarle RLS volvería a recorrer la tabla, que es lo que esta migración corrige.

CREATE OR REPLACE FUNCTION cartografia.predios_en_caja(caja geometry)
RETURNS SETOF bigint
LANGUAGE sql STABLE STRICT SECURITY DEFINER PARALLEL SAFE ROWS 500
SET search_path = pg_catalog, public, pg_temp AS $$
    SELECT p.predio_id
      FROM cartografia.predio p
     WHERE p.geom && caja AND p.estado <> 'baja';
$$;

REVOKE EXECUTE ON FUNCTION cartografia.predios_en_caja(geometry) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cartografia.predios_en_caja(geometry) TO catastro_app;

-- Teselas (ERS §10.2): mismo cuerpo que la 0053, con el filtro por predio_id.
CREATE OR REPLACE FUNCTION cartografia.mvt_predios(z integer, x integer, y integer, fondo text)
RETURNS bytea LANGUAGE sql STABLE SECURITY INVOKER PARALLEL SAFE
SET jit = off AS $$
    WITH limites AS MATERIALIZED (
        SELECT ST_TileEnvelope(z, x, y) AS env, s.consulta,
               ST_Transform(s.consulta, 4326) AS sobre_4326,
               CASE WHEN z < 15 THEN 512 WHEN z = 15 THEN 1024 ELSE 4096 END AS extension,
               fondo IS DISTINCT FROM 'plano' AS incluir_partes,
               fondo IS DISTINCT FROM 'satelital' AS incluir_cuerpos,
               -- Satelital de lejos usa la capa de piezas para verse igual que de cerca.
               (fondo = 'satelital' AND z < 16) AS lejos
          FROM (SELECT ST_TileEnvelope(z, x, y, margin => 1.0 / 64) AS consulta) s
    ), visibles AS MATERIALIZED (
        SELECT p.predio_id, p.uuid_publico::text AS id, p.clave_catastral, p.uso, p.estado,
               p.estado_fisico, p.tipo_predio, p.tipo_registro, p.superficie_m2, p.superficie_calc_m2,
               p.geom, p.tramo_frente_id
          FROM limites l
         CROSS JOIN LATERAL (
            SELECT p.* FROM cartografia.predios_en_caja(CASE WHEN z >= 13 THEN l.sobre_4326 END) c (predio_id)
             -- LATERAL: un Index Scan por predio_pkey para cada id (sin LATERAL el planificador recorría la tabla).
             CROSS JOIN LATERAL (SELECT * FROM cartografia.predio q WHERE q.predio_id = c.predio_id OFFSET 0) p
             WHERE z >= 13 AND p.estado <> 'baja' AND p.geom && l.sobre_4326
               AND (z >= 15 OR (p.superficie_calc_m2 >= CASE z WHEN 13 THEN 400 ELSE 175 END
                   AND p.estado_fisico IS DISTINCT FROM 'baldio'
                   AND (p.estado_fisico IS NOT NULL OR p.tipo_predio <> 'rural')))
             ORDER BY CASE WHEN z < 16 THEN p.superficie_calc_m2 END DESC NULLS LAST,
                      CASE WHEN z < 16 THEN p.predio_id END
             LIMIT CASE z WHEN 13 THEN 3000 WHEN 14 THEN 2000 WHEN 15 THEN 750 END
         ) p
    ), recortados AS MATERIALIZED (
        SELECT p.*, ST_AsMVTGeom(ST_Transform(
                   CASE WHEN z < 17 AND ST_NPoints(p.geom) > 5
                        THEN ST_SimplifyPreserveTopology(p.geom, CASE z WHEN 13 THEN 0.00004 WHEN 14 THEN 0.00003
                                                                       WHEN 15 THEN 0.00002 ELSE 0.000005 END)
                        ELSE p.geom END, 3857), l.env, l.extension, l.extension / 64, true) AS mvt
          FROM visibles p CROSS JOIN limites l
    ), modelos AS MATERIALIZED (
        SELECT p.*, v.categoria, v.niveles, v.variante,
               (z >= 17 OR v.categoria IN ('escuela', 'comercio', 'edificio') OR
                   (v.categoria = 'casa' AND p.superficie_calc_m2 >= 90)) AS detalle
          FROM recortados p
         CROSS JOIN LATERAL cartografia.clasificacion_3d(p.estado_fisico, p.tipo_predio, p.uso, p.tipo_registro,
                           p.superficie_m2, abs(hashtext(p.id)::bigint)) v
         WHERE ST_Dimension(p.mvt) = 2 AND NOT ST_IsEmpty(p.mvt)
    ), predios AS (
        SELECT v.mvt AS geom, v.id, v.clave_catastral, v.uso::text AS uso, v.estado::text AS estado,
               v.categoria, v.niveles, v.variante FROM modelos v
    ), cache AS MATERIALIZED (
        SELECT c.* FROM limites l
         CROSS JOIN LATERAL cartografia.leer_piezas_3d(l.consulta, (
            SELECT array_agg(v.predio_id) FROM modelos v
             WHERE (z >= 16 OR l.lejos) AND v.categoria <> 'baldio'
               AND (v.categoria = 'escuela' OR v.superficie_m2 > 5000 OR v.superficie_calc_m2 > 5000)
         )) c
         -- Los conjuntos precalculados pesan poco: se mandan completos en todo zoom para que no cambien al acercarse.
         WHERE c.parte = 'plano' OR (l.incluir_partes AND c.nivel = 'alto')
    ), planos_cache AS MATERIALIZED (
        SELECT predio_id, geom, alto FROM cache WHERE parte = 'plano'
    ), sin_cache AS (
        SELECT v.* FROM modelos v CROSS JOIN limites l
         WHERE l.incluir_partes AND z >= 16 AND v.detalle AND v.categoria <> 'baldio'
           AND NOT EXISTS (SELECT 1 FROM planos_cache c WHERE c.predio_id = v.predio_id)
    ), faltantes AS MATERIALIZED (
        SELECT v.* FROM sin_cache v WHERE z >= 18
        UNION ALL
        (SELECT v.* FROM sin_cache v WHERE z BETWEEN 16 AND 17
         -- Limita el trabajo en vivo en los zooms de barrio y prioriza hitos.
         ORDER BY (v.categoria IN ('escuela', 'comercio', 'edificio')) DESC,
                  v.superficie_calc_m2 DESC NULLS LAST, v.predio_id
         LIMIT CASE z WHEN 16 THEN 96 ELSE 128 END)
    ), calles AS MATERIALIZED (
        SELECT c.tramo_id, ST_Transform(c.geom, 32615) AS geom
          FROM (SELECT DISTINCT tramo_frente_id FROM faltantes WHERE tramo_frente_id IS NOT NULL) f
          JOIN cartografia.tramo_calle c ON c.tramo_id = f.tramo_frente_id
    ), cuerpos AS MATERIALIZED (
        SELECT CASE WHEN ST_Dimension(r.geom) = 2 AND NOT ST_IsEmpty(r.geom) THEN r.geom ELSE v.mvt END AS geom,
               v.id, v.categoria, v.variante, v.detalle,
               coalesce(c.alto, CASE WHEN v.categoria = 'escuela' AND v.superficie_m2 >= 15000 THEN 14.0
                    WHEN v.categoria = 'comercio' AND v.superficie_m2 >= 10000 THEN 8.8
                    ELSE cartografia.alto_cuerpo_3d(v.categoria, v.niveles, v.variante) END) AS alto
          FROM modelos v CROSS JOIN limites l
          LEFT JOIN planos_cache c ON c.predio_id = v.predio_id
         CROSS JOIN LATERAL (
            SELECT ST_AsMVTGeom(coalesce(c.geom, CASE WHEN z >= 16 THEN
                CASE WHEN v.superficie_calc_m2 >= 4000 THEN cartografia.huella_cuerpo_3d(v.geom, 17)
                     ELSE ST_Buffer(ST_Transform(v.geom, 3857), -0.75, 'join=mitre') END
                -- De lejos la casa ocupa su lote menos el retiro, como al acercarse.
                WHEN l.lejos THEN ST_Buffer(ST_Transform(v.geom, 3857), -2.0, 'join=mitre')
                END), l.env, l.extension, l.extension / 64, true) AS geom OFFSET 0
         ) r
         WHERE v.categoria <> 'baldio'
           AND (l.incluir_cuerpos OR l.lejos OR (z = 16 AND v.detalle IS NOT TRUE))
           AND NOT (l.lejos AND c.predio_id IS NOT NULL)
    ), plano AS (
        SELECT c.geom, c.id, c.categoria, 0 AS base, c.alto FROM cuerpos c
    ), partes AS (
        SELECT c.geom, c.id, c.categoria, 'cuerpo' AS parte, 0.0::double precision AS base, c.alto,
               CASE WHEN c.categoria = 'obra' THEN 'losa' ELSE 'muro' END AS material, c.variante
          FROM cuerpos c CROSS JOIN limites l WHERE l.lejos OR (z = 16 AND c.detalle IS NOT TRUE)
        UNION ALL
        SELECT v.mvt, v.id, v.categoria, 'cuerpo', 0.0::double precision,
               cartografia.alto_cuerpo_3d(v.categoria, v.niveles, v.variante),
               CASE WHEN v.categoria = 'obra' THEN 'losa' ELSE 'muro' END, v.variante
          FROM modelos v CROSS JOIN limites l
         WHERE l.incluir_partes AND z BETWEEN 16 AND 17 AND v.detalle AND v.categoria <> 'baldio'
           AND NOT EXISTS (SELECT 1 FROM planos_cache c WHERE c.predio_id = v.predio_id)
           AND NOT EXISTS (SELECT 1 FROM faltantes f WHERE f.predio_id = v.predio_id)
        UNION ALL
        SELECT ST_AsMVTGeom(t.geom, l.env, l.extension, l.extension / 64, true) AS geom,
               v.id, v.categoria, t.parte, t.base, t.alto, t.material, t.variante
          FROM cache t JOIN modelos v ON v.predio_id = t.predio_id CROSS JOIN limites l
         WHERE (l.lejos OR (z >= 16 AND v.detalle)) AND v.categoria <> 'baldio' AND t.parte <> 'plano'
        UNION ALL
        SELECT ST_AsMVTGeom(CASE WHEN z < 18 AND ST_NPoints(g.geom) > 12
                                  THEN ST_SimplifyPreserveTopology(g.geom, 0.075) ELSE g.geom END,
                            l.env, l.extension, l.extension / 64, true) AS geom,
               f.id, f.categoria, t.parte, t.base, t.alto, t.material, f.variante
          FROM faltantes f CROSS JOIN limites l
          LEFT JOIN calles c ON c.tramo_id = f.tramo_frente_id
         CROSS JOIN LATERAL cartografia.partes_3d_utm(f.geom, CASE WHEN z < 18 THEN 17 ELSE 18 END,
                                                      f.categoria, f.niveles, f.variante, c.geom) t
         CROSS JOIN LATERAL (SELECT ST_Transform(t.geom, 3857) AS geom OFFSET 0) g
    )
    SELECT CASE WHEN l.incluir_cuerpos THEN coalesce((SELECT ST_AsMVT(p, 'cuerpos', l.extension, 'geom') FROM plano p), ''::bytea)
                ELSE ''::bytea END
        || CASE WHEN z >= 15 THEN coalesce((SELECT ST_AsMVT(p, 'predios', l.extension, 'geom') FROM predios p), ''::bytea)
                ELSE ''::bytea END
        || CASE WHEN l.incluir_partes AND (z >= 16 OR l.lejos)
                THEN coalesce((SELECT ST_AsMVT(p, 'partes', l.extension, 'geom') FROM partes p), ''::bytea)
                ELSE ''::bytea END
      FROM limites l;
$$;

-- Editor (RF-EDI): el traslape se busca solo entre los predios de la caja del trazo.
CREATE OR REPLACE FUNCTION cartografia.validar_trazo(g geometry, p_excluir bigint[])
 RETURNS TABLE(area_m2 numeric, dentro_municipio boolean, manzana_id bigint, manzana text, traslape text)
 LANGUAGE sql
 STABLE
AS $function$
    SELECT round(ST_Area(ST_Transform(g, 32615))::numeric, 2),
           EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_CoveredBy(g, m.geom)),
           z.manzana_id, z.numero::text,
           (SELECT coalesce(p.clave_catastral::text, 'en trámite ' || p.predio_id)
              FROM cartografia.predios_en_caja(g) c (predio_id)
             CROSS JOIN LATERAL (SELECT * FROM cartografia.predio q WHERE q.predio_id = c.predio_id OFFSET 0) p
             WHERE p.predio_id <> ALL (p_excluir) AND p.estado <> 'baja' AND p.nivel = '00'
               AND p.geom && g AND ST_Relate(p.geom, g, '2********')
             LIMIT 1)
      FROM (SELECT 1) uno
      LEFT JOIN LATERAL (SELECT z.manzana_id, z.numero FROM cartografia.manzana z
                          WHERE z.geom && g AND ST_CoveredBy(g, ST_Buffer(z.geom::geography, 0.5)::geometry)
                          LIMIT 1) z ON true
$function$;

CREATE OR REPLACE FUNCTION cartografia.fn_predio_geom()
 RETURNS trigger
 LANGUAGE plpgsql
AS $function$
DECLARE
    v_choca bigint;
BEGIN
    IF NEW.geom IS NULL THEN
        RETURN NEW;
    END IF;
    NEW.superficie_calc_m2 := round(ST_Area(ST_Transform(NEW.geom, 32615))::numeric, 2);

    IF NOT EXISTS (SELECT 1 FROM cartografia.municipio m
                   WHERE m.municipio_id = NEW.municipio AND ST_CoveredBy(NEW.geom, m.geom)) THEN
        RAISE EXCEPTION 'El predio queda fuera del límite municipal' USING ERRCODE = 'P0001';
    END IF;

    IF NEW.manzana_id IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM cartografia.manzana z
        WHERE z.manzana_id = NEW.manzana_id AND ST_CoveredBy(NEW.geom, ST_Buffer(z.geom::geography, 0.5)::geometry)) THEN
        RAISE EXCEPTION 'El predio no cae dentro de su manzana' USING ERRCODE = 'P0002';
    END IF;

    SELECT p.predio_id INTO v_choca
    FROM cartografia.predios_en_caja(NEW.geom) c (predio_id)
    CROSS JOIN LATERAL (SELECT * FROM cartografia.predio q WHERE q.predio_id = c.predio_id OFFSET 0) p
    WHERE p.predio_id <> NEW.predio_id
      AND p.estado <> 'baja'
      AND p.nivel = '00'                       -- los departamentos de condominio comparten suelo
      AND p.geom && NEW.geom
      AND ST_Relate(p.geom, NEW.geom, '2********')
    LIMIT 1;
    IF v_choca IS NOT NULL AND NEW.nivel = '00' THEN
        RAISE EXCEPTION 'Traslape con el predio %', v_choca USING ERRCODE = 'P0003';
    END IF;

    NEW.actualizado_en := now();
    RETURN NEW;
END $function$;
