-- =====================================================================
-- 0046 · Volumen 3D ilustrativo de cada predio (RF-MAP-07, ADR-0009)
-- Categoría y niveles inventados pero fijos por predio (hash del UUID):
-- dos casas pegadas salen de alturas distintas y cada predio se ve igual
-- en cada visita. No es un dato catastral: no se guarda en ninguna tabla.
-- =====================================================================
CREATE FUNCTION cartografia.volumen_3d(
    p cartografia.predio,
    OUT categoria text,   -- baldio, casa, edificio, comercio, industria, publico, obra
    OUT niveles smallint, -- 0 = plano (baldío)
    OUT variante smallint -- 0..3: color o textura dentro de su categoría
)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    WITH h AS (
        SELECT abs(hashtext(p.uuid_publico::text)::bigint) AS n
    ), c AS (
        SELECT n,
               CASE
                   WHEN p.estado_fisico = 'baldio' OR (p.estado_fisico IS NULL AND p.tipo_predio = 'rural') THEN 'baldio'
                   WHEN p.estado_fisico IN ('en_construccion', 'precaria') THEN 'obra'
                   WHEN p.tipo_registro <> 'privado' THEN 'publico'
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
                   ELSE                  1 + (n / 100) % 3
               END,
               -- Un lote enorme levantado completo sería una losa gigante: se queda bajo.
               CASE WHEN p.superficie_m2 > 10000 THEN 1 ELSE 99 END
           )::smallint,
           ((n / 10000) % 4)::smallint
      FROM c;
$$;

-- Las teselas de predios llevan su volumen para la capa 3D.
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
    )
    SELECT ST_AsMVT(mvt, 'predios', 4096, 'geom') FROM mvt;
$$;
