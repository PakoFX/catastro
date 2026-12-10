-- PAK-20 (#317): el volumen ilustrativo requiere una construcción vigente en el padrón.
CREATE FUNCTION cartografia.clasificacion_3d(
    fisico catalogo.estado_fisico, tipo catalogo.tipo_predio, uso catalogo.uso_predio,
    registro catalogo.tipo_registro, superficie numeric, n bigint, id_predio bigint,
    OUT categoria text, OUT niveles smallint, OUT variante smallint
)
LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT v.* FROM cartografia.clasificacion_3d(
        CASE WHEN EXISTS (SELECT 1 FROM cartografia.construccion c WHERE c.predio_id = id_predio AND c.vigente)
             THEN fisico ELSE 'baldio'::catalogo.estado_fisico END, tipo, uso, registro, superficie, n) v;
$$;

CREATE OR REPLACE FUNCTION cartografia.volumen_3d(
    p cartografia.predio, OUT categoria text, OUT niveles smallint, OUT variante smallint
)
LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT v.* FROM cartografia.clasificacion_3d(p.estado_fisico, p.tipo_predio, p.uso, p.tipo_registro,
        p.superficie_m2, abs(hashtext(p.uuid_publico::text)::bigint), p.predio_id) v;
$$;

CREATE OR REPLACE FUNCTION cartografia.candidato_cache_3d(p cartografia.predio)
RETURNS boolean LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT CASE
        WHEN p.geom IS NULL OR p.estado = 'baja' OR p.estado_fisico = 'baldio'
          OR (p.estado_fisico IS NULL AND p.tipo_predio = 'rural') THEN false
        -- Las plazas y los fraccionamientos superan este umbral geométrico.
        WHEN p.superficie_m2 > 5000 OR p.superficie_calc_m2 > 5000 THEN true
        WHEN p.superficie_m2 >= 1000 AND (p.tipo_registro <> 'privado' OR p.uso = 'habitacional')
            THEN (SELECT v.categoria = 'escuela' FROM cartografia.volumen_3d(p) v)
        ELSE false
    END;
$$;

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
                           p.superficie_m2, abs(hashtext(p.id)::bigint), p.predio_id) v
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

-- Actualiza las piezas cuando una construcción entra o sale de vigencia, incluso en las cargas sintéticas.
CREATE FUNCTION cartografia.fn_construccion_piezas_3d()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    anterior bigint;
    nuevo bigint;
    p cartografia.predio;
BEGIN
    IF TG_OP <> 'INSERT' AND OLD.vigente THEN
        anterior := OLD.predio_id;
    END IF;
    IF TG_OP <> 'DELETE' AND NEW.vigente THEN
        nuevo := NEW.predio_id;
    END IF;
    IF anterior IS NOT DISTINCT FROM nuevo THEN
        RETURN NULL;
    END IF;

    FOR p IN SELECT v.* FROM cartografia.predio v
              WHERE v.predio_id IN (anterior, nuevo)
                AND (cartografia.candidato_cache_3d(v)
                     OR EXISTS (SELECT 1 FROM cartografia.pieza_3d c WHERE c.predio_id = v.predio_id))
              ORDER BY v.predio_id FOR NO KEY UPDATE
    LOOP
        PERFORM cartografia.refrescar_piezas_3d(p);
    END LOOP;
    RETURN NULL;
END;
$$;

REVOKE EXECUTE ON FUNCTION cartografia.fn_construccion_piezas_3d() FROM PUBLIC;
CREATE TRIGGER construccion_piezas_3d_aiud
    AFTER INSERT OR UPDATE OF predio_id, vigente OR DELETE ON cartografia.construccion
    FOR EACH ROW EXECUTE FUNCTION cartografia.fn_construccion_piezas_3d();

-- Quita piezas obsoletas e invalida las teselas con el disparador de cambio_mapa (0059).
DELETE FROM cartografia.pieza_3d p
 WHERE NOT EXISTS (SELECT 1 FROM cartografia.construccion c WHERE c.predio_id = p.predio_id AND c.vigente);
