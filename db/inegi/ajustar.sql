-- Ajusta la cartografía de INEGI a OpenStreetMap, que está trazado sobre imágenes satelitales. `make ajustar`.
--
-- INEGI generaliza sus manzanas: quedan corridas de 5 a 20 m del satelital, y cada zona hacia un lado distinto,
-- así que un solo corrimiento no sirve. Se arma un campo de desplazamientos ("rubber sheeting"):
--   1. Puntos de control: cada 10 m de cada calle de INEGI se busca la calle de OSM paralela (±20°) más cercana
--      (≤ 30 m). Cada punto aporta solo la distancia perpendicular a la calle (a lo largo de ella no se sabe).
--   2. Malla cada 100 m: en cada nodo, mínimos cuadrados ponderados (gaussiana de 150 m) de la traslación que
--      mejor explica esas distancias, con un término que la jala a cero donde no hay calles de OSM. Se descartan
--      los puntos que difieren más de 6 m de la primera estimación y se resuelve otra vez.
--   3. Las líneas se densifican cada 10 m y cada vértice de calles, frentes y AGEB se mueve con la interpolación
--      bilineal de la malla (fuera de ella se queda donde está). Un mismo punto siempre se mueve igual, así que los
--      bordes compartidos siguen pegados, y densificar evita que se abra una T que no comparte vértice.
-- La «gaussiana de 150 m» es exp(-(r/150)²): 150 m es la escala (σ ≈ 106 m), cortada a 300 m.
-- Entrada: /tmp/ajuste/{crudo/vialidades,crudo/frentes,crudo/ageb,osm}.geojson. Salida: la tabla `salida`.

\set ON_ERROR_STOP on
SET client_min_messages = warning;

CREATE TEMP TABLE crudo (capa text, ord bigint, props jsonb, g geometry);
INSERT INTO crudo
SELECT c, o, f->'properties', ST_Segmentize(ST_Transform(ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326), 32615), 10)
  FROM unnest(ARRAY['vialidades', 'frentes', 'ageb']) c,
       jsonb_array_elements(pg_read_file('/tmp/ajuste/crudo/' || c || '.geojson')::jsonb->'features') WITH ORDINALITY x(f, o);

CREATE TEMP TABLE osm AS
SELECT ST_Transform(ST_SetSRID(ST_GeomFromGeoJSON(f->'geometry'), 4326), 32615) AS g
  FROM jsonb_array_elements(pg_read_file('/tmp/ajuste/osm.geojson')::jsonb->'features') f;
CREATE INDEX ON osm USING gist (g);

-- 1. Puntos de control.
CREATE TEMP TABLE muestra AS
SELECT ST_LineInterpolatePoint(v.g, f) AS p,
       ST_Azimuth(ST_LineInterpolatePoint(v.g, greatest(f - 2 / ST_Length(v.g), 0)),
                  ST_LineInterpolatePoint(v.g, least(f + 2 / ST_Length(v.g), 1))) AS az
  FROM crudo v
 CROSS JOIN LATERAL generate_series(0, ceil(ST_Length(v.g) / 10)::int) n
 CROSS JOIN LATERAL (SELECT least(n * 10 / ST_Length(v.g), 1) AS f) t
 WHERE v.capa = 'vialidades' AND ST_Length(v.g) > 8;

CREATE TEMP TABLE control AS
SELECT m.p, c.nx, c.ny, c.d
  FROM muestra m
 CROSS JOIN LATERAL (
       SELECT cos(a.az) AS nx, -sin(a.az) AS ny,
              (ST_X(a.q) - ST_X(m.p)) * cos(a.az) - (ST_Y(a.q) - ST_Y(m.p)) * sin(a.az) AS d
         FROM (SELECT o.g, ST_ClosestPoint(o.g, m.p) AS q,
                      ST_Azimuth(ST_LineInterpolatePoint(o.g, greatest(ST_LineLocatePoint(o.g, m.p) - 2 / ST_Length(o.g), 0)),
                                 ST_LineInterpolatePoint(o.g, least(ST_LineLocatePoint(o.g, m.p) + 2 / ST_Length(o.g), 1))) AS az
                 FROM osm o
                WHERE ST_DWithin(o.g, m.p, 30) AND ST_Length(o.g) > 4
                ORDER BY o.g <-> m.p LIMIT 4) a
        WHERE abs(sin(a.az - m.az)) <= sin(radians(20))
        ORDER BY ST_Distance(a.g, m.p) LIMIT 1) c
 WHERE m.az IS NOT NULL;
CREATE INDEX ON control USING gist (p);

-- 2. Malla de desplazamientos.
CREATE TEMP TABLE malla AS
SELECT i, j, ST_SetSRID(ST_MakePoint(x0 + 100 * i, y0 + 100 * j), 32615) AS p, 0.0::float8 AS dx, 0.0::float8 AS dy
  FROM (SELECT floor(ST_XMin(e)) - 400 AS x0, floor(ST_YMin(e)) - 400 AS y0, ST_XMax(e) + 400 AS x1, ST_YMax(e) + 400 AS y1
          FROM (SELECT ST_Extent(g)::geometry AS e FROM crudo) z) b
 CROSS JOIN generate_series(0, ceil((x1 - x0) / 100)::int) i
 CROSS JOIN generate_series(0, ceil((y1 - y0) / 100)::int) j;
CREATE INDEX ON malla (i, j);

CREATE FUNCTION pg_temp.resolver() RETURNS void LANGUAGE sql AS $$
  UPDATE malla m SET dx = s.dx, dy = s.dy
    FROM (SELECT m2.i, m2.j,
                 (s.byy * s.bx - s.bxy * s.by) / nullif(s.axx * s.ayy - s.axy * s.axy, 0) AS dx,
                 (s.axx * s.by - s.axy * s.bx) / nullif(s.axx * s.ayy - s.axy * s.axy, 0) AS dy
            FROM malla m2
           CROSS JOIN LATERAL (
                 SELECT 3 + sum(w * nx * nx) AS axx, 3 + sum(w * ny * ny) AS ayy, sum(w * nx * ny) AS axy,
                        3 + sum(w * ny * ny) AS byy, sum(w * nx * ny) AS bxy,
                        coalesce(sum(w * nx * d), 0) AS bx, coalesce(sum(w * ny * d), 0) AS by
                   FROM (SELECT c.nx, c.ny, c.d, exp(-power(ST_Distance(c.p, m2.p) / 150, 2)) AS w
                           FROM control c WHERE ST_DWithin(c.p, m2.p, 300)) k) s) s
   WHERE (m.i, m.j) = (s.i, s.j) AND s.dx IS NOT NULL
$$;

-- Desplazamiento de un punto: bilineal entre los cuatro nodos que lo rodean.
CREATE FUNCTION pg_temp.mover(punto geometry) RETURNS geometry LANGUAGE sql STABLE AS $$
  SELECT ST_Translate(punto,
           (1 - fx) * (1 - fy) * a.dx + fx * (1 - fy) * b.dx + (1 - fx) * fy * c.dx + fx * fy * d.dx,
           (1 - fx) * (1 - fy) * a.dy + fx * (1 - fy) * b.dy + (1 - fx) * fy * c.dy + fx * fy * d.dy)
    FROM (SELECT (ST_X(punto) - x0) / 100 AS u, (ST_Y(punto) - y0) / 100 AS v
            FROM (SELECT ST_X(malla.p) AS x0, ST_Y(malla.p) AS y0 FROM malla WHERE i = 0 AND j = 0) o) t
   CROSS JOIN LATERAL (SELECT floor(u)::int AS i, floor(v)::int AS j, u - floor(u) AS fx, v - floor(v) AS fy) e
    JOIN malla a ON (a.i, a.j) = (e.i, e.j)
    JOIN malla b ON (b.i, b.j) = (e.i + 1, e.j)
    JOIN malla c ON (c.i, c.j) = (e.i, e.j + 1)
    JOIN malla d ON (d.i, d.j) = (e.i + 1, e.j + 1)
$$;

-- Resumen de los puntos de control, antes del rechazo de atípicos.
SELECT count(*) AS puntos_de_control,
       round(percentile_cont(0.5) WITHIN GROUP (ORDER BY abs(d))::numeric, 1) AS mediana_antes_m,
       round(percentile_cont(0.9) WITHIN GROUP (ORDER BY abs(d))::numeric, 1) AS p90_antes_m
  FROM control;
SELECT pg_temp.resolver();
DELETE FROM control c
 WHERE abs((ST_X(pg_temp.mover(c.p)) - ST_X(c.p)) * c.nx + (ST_Y(pg_temp.mover(c.p)) - ST_Y(c.p)) * c.ny - c.d) > 6;
UPDATE malla SET dx = 0, dy = 0;
SELECT pg_temp.resolver();
SELECT count(*) AS controles_tras_rechazo FROM control;

-- 3. Mover cada vértice y rearmar las geometrías (líneas y polígonos con sus anillos).
CREATE TEMP TABLE salida AS
WITH pts AS (
  SELECT k.capa, k.ord, d.path, coalesce(pg_temp.mover(d.geom), d.geom) AS p
    FROM crudo k CROSS JOIN LATERAL ST_DumpPoints(k.g) d),
     lineas AS (
  SELECT capa, ord, ST_MakeLine(p ORDER BY path[1]) AS g FROM pts WHERE capa <> 'ageb' GROUP BY capa, ord),
     anillos AS (
  SELECT ord, path[1] AS anillo, ST_MakeLine(p ORDER BY path[2]) AS g FROM pts WHERE capa = 'ageb' GROUP BY ord, path[1]),
     poligonos AS (
  SELECT ord, ST_MakePolygon(max(g) FILTER (WHERE anillo = 1),
                             coalesce(array_agg(g ORDER BY anillo) FILTER (WHERE anillo > 1), '{}')) AS g
    FROM anillos GROUP BY ord)
SELECT k.capa, k.ord, k.props, ST_Transform(coalesce(l.g, p.g), 4326) AS g
  FROM crudo k
  LEFT JOIN lineas l ON (l.capa, l.ord) = (k.capa, k.ord)
  LEFT JOIN poligonos p ON k.capa = 'ageb' AND p.ord = k.ord;

-- Resumen del campo final.
SELECT round(max(sqrt(dx * dx + dy * dy))::numeric, 1) AS maximo_m,
       round(percentile_cont(0.5) WITHIN GROUP (ORDER BY sqrt(dx * dx + dy * dy)) FILTER (WHERE dx <> 0 OR dy <> 0)::numeric, 1) AS mediana_m
  FROM malla;

-- GeoJSON de salida, con las mismas propiedades y 7 decimales, como `make inegi`.
\pset format unaligned
\pset tuples_only on
\o /tmp/ajuste/vialidades.geojson
SELECT jsonb_build_object('type', 'FeatureCollection', 'features', jsonb_agg(jsonb_build_object(
         'type', 'Feature', 'properties', props, 'geometry', ST_AsGeoJSON(g, 7)::jsonb) ORDER BY ord))
  FROM salida WHERE capa = 'vialidades';
\o /tmp/ajuste/frentes.geojson
SELECT jsonb_build_object('type', 'FeatureCollection', 'features', jsonb_agg(jsonb_build_object(
         'type', 'Feature', 'properties', props, 'geometry', ST_AsGeoJSON(g, 7)::jsonb) ORDER BY ord))
  FROM salida WHERE capa = 'frentes';
\o /tmp/ajuste/ageb.geojson
SELECT jsonb_build_object('type', 'FeatureCollection', 'features', jsonb_agg(jsonb_build_object(
         'type', 'Feature', 'properties', props, 'geometry', ST_AsGeoJSON(g, 7)::jsonb) ORDER BY ord))
  FROM salida WHERE capa = 'ageb';
\o
