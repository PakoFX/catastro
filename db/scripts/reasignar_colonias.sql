-- Reasigna las colonias de una base que ya tiene datos (producción) a las de db/colonias/colonias.geojson.
-- Mismas reglas que Catastro.Datagen/ColoniasReales.cs y Reales.cs:
--   * cada colonia se recorta al municipio; la que queda vacía no se carga;
--   * cada predio toma la colonia de su manzana (la que cubre un punto de la manzana; si ninguna, la más cercana);
--     sin manzana, la de su polígono; sin polígono, la que cubre a su colonia anterior;
--   * cada tramo de calle toma la colonia más cercana a menos de ~30 m (0.0003°), o ninguna.
-- Todo en UNA transacción: si algo falla no cambia nada. Predios, valores, servicios, trámites y pagos no se tocan
-- (el valor del suelo y los servicios van por tramo, no por colonia).
--
-- Uso (con el GeoJSON dentro del contenedor):
--   copiar db/colonias/colonias.geojson a /tmp/colonias.geojson y correr
--   psql -U <dueño> -d catastro -f reasignar_colonias.sql
-- Respaldar antes. Para revertir: restaurar el respaldo.

\set ON_ERROR_STOP 1
\set geojson `cat /tmp/colonias.geojson`
BEGIN;
-- Sin app.usuario_id: la bitácora deja usuario NULL (proceso de sistema).


CREATE TEMP TABLE col_nueva ON COMMIT DROP AS
SELECT (n - 1)::int AS i,
       f->'properties'->>'nombre' AS nombre,
       f->'properties'->>'tipo' AS tipo,
       f->'properties'->>'cp' AS cp,
       ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Intersection(ST_SetSRID(ST_GeomFromGeoJSON(f->>'geometry'), 4326), m.geom)), 3)) AS g,
       NULL::bigint AS colonia_id
  FROM jsonb_array_elements(:'geojson'::jsonb->'features') WITH ORDINALITY AS t(f, n), cartografia.municipio m
 WHERE m.municipio_id = '040';

DO $$
BEGIN
    IF (SELECT count(*) FROM col_nueva) < 100 THEN
        RAISE EXCEPTION 'El GeoJSON trae % colonias: ¿es el archivo correcto?', (SELECT count(*) FROM col_nueva);
    END IF;
    IF EXISTS (SELECT 1 FROM col_nueva WHERE coalesce(trim(nombre), '') = '' OR coalesce(trim(tipo), '') = '' OR cp !~ '^\d{5}$') THEN
        RAISE EXCEPTION 'Hay colonias sin nombre, sin tipo o con CP inválido';
    END IF;
END $$;

-- Las anteriores, para el respaldo de los predios sin polígono.
CREATE TEMP TABLE col_vieja ON COMMIT DROP AS SELECT colonia_id, geom FROM cartografia.colonia;

-- Colonias nuevas, en el orden del archivo.
WITH ins AS (
    INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
    SELECT nombre, tipo, cp, g FROM col_nueva WHERE NOT ST_IsEmpty(g) ORDER BY i
    RETURNING colonia_id, nombre, geom)
UPDATE col_nueva c SET colonia_id = ins.colonia_id FROM ins WHERE ins.geom = c.g AND ins.nombre = c.nombre;
CREATE INDEX ON col_nueva USING gist (g);
ANALYZE col_nueva;

-- Colonia de cada manzana.
CREATE TEMP TABLE mz_col ON COMMIT DROP AS
SELECT z.manzana_id,
       coalesce((SELECT r.colonia_id FROM col_nueva r
                  WHERE r.colonia_id IS NOT NULL AND r.g && z.geom AND ST_Covers(r.g, ST_PointOnSurface(z.geom))
                  ORDER BY ST_Area(r.g), r.i LIMIT 1),
                (SELECT r.colonia_id FROM col_nueva r WHERE r.colonia_id IS NOT NULL ORDER BY r.g <-> z.geom, r.i LIMIT 1)) AS colonia_id
  FROM cartografia.manzana z;

CREATE TEMP TABLE pred_col ON COMMIT DROP AS
SELECT p.predio_id,
       coalesce(mc.colonia_id,
                (SELECT r.colonia_id FROM col_nueva r
                  WHERE p.geom IS NOT NULL AND r.colonia_id IS NOT NULL AND ST_Covers(r.g, ST_PointOnSurface(p.geom))
                  ORDER BY ST_Area(r.g), r.i LIMIT 1),
                (SELECT r.colonia_id FROM col_nueva r
                  WHERE p.geom IS NOT NULL AND r.colonia_id IS NOT NULL ORDER BY r.g <-> p.geom, r.i LIMIT 1),
                (SELECT r.colonia_id FROM col_vieja v, col_nueva r
                  WHERE v.colonia_id = p.colonia_id AND r.colonia_id IS NOT NULL
                  ORDER BY r.g <-> ST_PointOnSurface(v.geom), r.i LIMIT 1)) AS colonia_id
  FROM cartografia.predio p LEFT JOIN mz_col mc ON mc.manzana_id = p.manzana_id
 WHERE p.colonia_id IS NOT NULL OR p.geom IS NOT NULL OR p.manzana_id IS NOT NULL;

UPDATE cartografia.predio p SET colonia_id = pc.colonia_id
  FROM pred_col pc
 WHERE pc.predio_id = p.predio_id AND p.colonia_id IS DISTINCT FROM pc.colonia_id;

UPDATE cartografia.tramo_calle t
   SET colonia_id = (SELECT r.colonia_id FROM col_nueva r
                      WHERE r.colonia_id IS NOT NULL AND ST_DWithin(r.g, t.geom, 0.0003) ORDER BY r.g <-> t.geom LIMIT 1);

-- Fuera las anteriores (ya nadie las referencia; si algo las usara, el DELETE falla y no cambia nada).
DELETE FROM cartografia.colonia c USING col_vieja v WHERE c.colonia_id = v.colonia_id;

-- Lo que sale de predios y servicios.
REFRESH MATERIALIZED VIEW cartografia.mv_servicio_tramo_actual;
REFRESH MATERIALIZED VIEW cartografia.mv_servicios_predio;

SELECT (SELECT count(*) FROM cartografia.colonia) AS colonias,
       (SELECT count(*) FROM cartografia.predio WHERE colonia_id IS NULL) AS predios_sin_colonia,
       (SELECT count(*) FROM cartografia.tramo_calle WHERE colonia_id IS NULL) AS tramos_sin_colonia;

COMMIT;
