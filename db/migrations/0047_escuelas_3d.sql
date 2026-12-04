-- =====================================================================
-- 0047 · Escuelas en la vista 3D (RF-MAP-07, ADR-0009)
-- El padrón no dice qué predio es escuela: como la altura, se inventa.
-- Escuela pública: dominio público o institución de 1,000 a 50,000 m².
-- Escuela privada: uno de cada 25 lotes habitacionales de 2,000 a 20,000 m².
-- No se levanta como bloque: lleva barda en la orilla y salones adentro
-- (cartografia.partes_3d), en la capa `partes` de la tesela.
-- =====================================================================
CREATE OR REPLACE FUNCTION cartografia.volumen_3d(
    p cartografia.predio,
    OUT categoria text,   -- baldio, casa, edificio, comercio, industria, publico, escuela, obra
    OUT niveles smallint, -- 0 = plano (baldío); en la escuela, los de sus salones
    OUT variante smallint -- 0..3: color dentro de su categoría
)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    WITH h AS (
        SELECT abs(hashtext(p.uuid_publico::text)::bigint) AS n
    ), c AS (
        SELECT n,
               CASE
                   WHEN p.estado_fisico = 'baldio' OR (p.estado_fisico IS NULL AND p.tipo_predio = 'rural') THEN 'baldio'
                   WHEN p.estado_fisico IN ('en_construccion', 'precaria') THEN 'obra'
                   WHEN p.tipo_registro <> 'privado' AND p.superficie_m2 BETWEEN 1000 AND 50000 THEN 'escuela'
                   WHEN p.tipo_registro <> 'privado' THEN 'publico'
                   WHEN p.uso = 'habitacional' AND n % 25 = 0 AND p.superficie_m2 BETWEEN 2000 AND 20000 THEN 'escuela'
                   WHEN p.uso = 'comercial' THEN 'comercio'
                   WHEN p.uso = 'industrial' THEN 'industria'
                   -- Uno de cada doce lotes habitacionales medianos es edificio.
                   WHEN n % 12 = 0 AND p.superficie_m2 BETWEEN 200 AND 5000 THEN 'edificio'
                   ELSE 'casa'
               END AS cat
          FROM h
    )
    SELECT cat,
           LEAST(
               CASE cat
                   WHEN 'baldio'    THEN 0
                   WHEN 'obra'      THEN 1
                   WHEN 'casa'      THEN 1 + (n / 100) % 3
                   WHEN 'edificio'  THEN 4 + (n / 100) % 9
                   WHEN 'comercio'  THEN 1 + (n / 100) % 4
                   WHEN 'industria' THEN 2 + (n / 100) % 2
                   WHEN 'escuela'   THEN 1 + (n / 100) % 2
                   ELSE                  1 + (n / 100) % 3
               END,
               -- Un lote enorme levantado completo sería una losa gigante: se queda bajo. La escuela no se
               -- levanta completa (son salones sueltos), así que no aplica.
               CASE WHEN p.superficie_m2 > 10000 AND cat <> 'escuela' THEN 1 ELSE 99 END
           )::smallint,
           ((n / 10000) % 4)::smallint
      FROM c;
$$;

-- Barda y salones de una escuela, en EPSG:4326. Se calculan en UTM 15N (metros):
-- barda = anillo de 0.6 m por la orilla del lote; salones = cuadros de 9 m en
-- filas, una de cada tres, dentro del lote menos 6 m de orilla (patios entre
-- filas). Si no cabe ninguna fila, un solo edificio a 4 m de la barda.
-- Sin geometría, nada.
CREATE FUNCTION cartografia.partes_3d(p cartografia.predio)
RETURNS TABLE (parte text, niveles smallint, geom geometry)
LANGUAGE sql STABLE PARALLEL SAFE AS $$
    WITH b AS (
        SELECT ST_Transform(p.geom, 32615) AS g,
               (SELECT v.niveles FROM cartografia.volumen_3d(p) v) AS niv
    ), interior AS (
        SELECT ST_Buffer(g, -6) AS i FROM b
    ), salones AS (
        SELECT ST_Buffer(c.geom, -0.7, 'join=mitre') AS s
          FROM interior, ST_SquareGrid(9, interior.i) c
         WHERE NOT ST_IsEmpty(interior.i) AND c.j % 3 = 0 AND ST_Within(c.geom, interior.i)
    )
    SELECT 'barda', 1::smallint, ST_Transform(ST_Difference(g, ST_Buffer(g, -0.6)), 4326) FROM b WHERE g IS NOT NULL
    UNION ALL
    SELECT 'salon', niv, ST_Transform(s, 4326) FROM salones, b
    UNION ALL
    SELECT 'salon', niv, ST_Transform(ST_Buffer(g, -4), 4326) FROM b
     WHERE NOT EXISTS (SELECT 1 FROM salones) AND NOT ST_IsEmpty(ST_Buffer(g, -4));
$$;

-- Las teselas suman la capa `partes` (desde z16, solo escuelas): `id` del predio, `parte` (barda o salon)
-- y `niveles`. Igual que `predios`, pasa por RLS: el ciudadano solo recibe las de sus predios.
CREATE OR REPLACE FUNCTION cartografia.mvt_predios(z integer, x integer, y integer)
RETURNS bytea LANGUAGE sql STABLE PARALLEL SAFE AS $$
    WITH limites AS (
        SELECT ST_TileEnvelope(z, x, y) AS env
    ), mvt AS (
        SELECT ST_AsMVTGeom(
                   ST_Transform(CASE WHEN z < 17 THEN ST_SimplifyPreserveTopology(p.geom, 0.000005) ELSE p.geom END, 3857),
                   l.env, 4096, 64, true) AS geom,
               p.uuid_publico::text AS id,
               p.clave_catastral, p.uso::text AS uso, p.estado::text AS estado,
               v.categoria, v.niveles, v.variante
        FROM cartografia.predio p
        CROSS JOIN limites l
        CROSS JOIN LATERAL cartografia.volumen_3d(p) v
        WHERE p.estado <> 'baja'
          AND p.geom && ST_Transform(l.env, 4326)
          AND z >= 15
    ), partes AS (
        SELECT ST_AsMVTGeom(ST_Transform(t.geom, 3857), l.env, 4096, 64, true) AS geom,
               p.uuid_publico::text AS id, t.parte, t.niveles, v.variante
        FROM cartografia.predio p
        CROSS JOIN limites l
        CROSS JOIN LATERAL cartografia.volumen_3d(p) v
        CROSS JOIN LATERAL cartografia.partes_3d(p) t
        WHERE p.estado <> 'baja'
          AND v.categoria = 'escuela'
          AND p.geom && ST_Transform(l.env, 4326)
          AND z >= 16
    )
    SELECT coalesce((SELECT ST_AsMVT(mvt, 'predios', 4096, 'geom') FROM mvt), ''::bytea)
        || coalesce((SELECT ST_AsMVT(partes, 'partes', 4096, 'geom') FROM partes), ''::bytea);
$$;
