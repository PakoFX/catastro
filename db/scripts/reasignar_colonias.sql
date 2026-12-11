-- Reasigna las colonias de una base que ya tiene datos (producción) a las de db/colonias/colonias.geojson.
-- Mismas reglas que Catastro.Datagen/ColoniasReales.cs y Reales.cs:
--   * cada colonia se recorta al municipio; la que queda vacía no se carga;
--   * cada predio toma la colonia de su manzana (la que cubre un punto de la manzana; si ninguna, la más cercana);
--     sin manzana, la de su polígono; sin polígono, la más cercana a su colonia anterior;
--   * cada tramo de calle toma la colonia más cercana a menos de ~30 m (0.0003°), o ninguna.
-- Predios, valores, servicios, trámites y pagos no cambian (el valor del suelo y los servicios van por tramo).
--
-- Tres pasos:
--   1. Una transacción: inserta las colonias nuevas y calcula la colonia de cada predio (tablas public.reasignar_*).
--   2. Predios por lotes de 2 000, con COMMIT entre lotes. En una sola transacción, la bitácora (una fila por predio)
--      se vuelve cuadrática: cada fila actualiza auditoria.bitacora_cabeza y sus versiones muertas no se limpian
--      hasta el commit. Mientras corre, unos predios tienen la colonia nueva y otros la anterior; las dos existen.
--   3. Una transacción: tramos, se borran las colonias anteriores y las tablas de trabajo, y se refrescan las vistas.
-- Si se corta en el paso 2 o 3, se vuelve a correr desde el paso 2 (el 1 se detiene si ya corrió).
--
-- Uso: copiar db/colonias/colonias.geojson a /tmp/colonias.geojson y correr, como dueño de la base y fuera de
-- una transacción:  psql -U <dueño> -d catastro -f reasignar_colonias.sql
-- Respaldar antes. Para revertir: restaurar el respaldo.

\set ON_ERROR_STOP 1
\set geojson `cat /tmp/colonias.geojson`

-- Paso 1 ---------------------------------------------------------------------------------------------------------
BEGIN;

-- Falla si ya corrió: las tablas de trabajo siguen ahí hasta el paso 3.
CREATE TABLE public.reasignar_col_vieja AS SELECT colonia_id, geom FROM cartografia.colonia;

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

WITH ins AS (
    INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
    SELECT nombre, tipo, cp, g FROM col_nueva WHERE NOT ST_IsEmpty(g) ORDER BY i
    RETURNING colonia_id, nombre, geom)
UPDATE col_nueva c SET colonia_id = ins.colonia_id FROM ins WHERE ins.geom = c.g AND ins.nombre = c.nombre;
CREATE INDEX ON col_nueva USING gist (g);
ANALYZE col_nueva;

CREATE TEMP TABLE mz_col ON COMMIT DROP AS
SELECT z.manzana_id,
       coalesce((SELECT r.colonia_id FROM col_nueva r
                  WHERE r.colonia_id IS NOT NULL AND r.g && z.geom AND ST_Covers(r.g, ST_PointOnSurface(z.geom))
                  ORDER BY ST_Area(r.g), r.i LIMIT 1),
                (SELECT r.colonia_id FROM col_nueva r WHERE r.colonia_id IS NOT NULL ORDER BY r.g <-> z.geom, r.i LIMIT 1)) AS colonia_id
  FROM cartografia.manzana z;

CREATE TABLE public.reasignar_predio AS
SELECT p.predio_id,
       coalesce(mc.colonia_id,
                (SELECT r.colonia_id FROM col_nueva r
                  WHERE p.geom IS NOT NULL AND r.colonia_id IS NOT NULL AND ST_Covers(r.g, ST_PointOnSurface(p.geom))
                  ORDER BY ST_Area(r.g), r.i LIMIT 1),
                (SELECT r.colonia_id FROM col_nueva r
                  WHERE p.geom IS NOT NULL AND r.colonia_id IS NOT NULL ORDER BY r.g <-> p.geom, r.i LIMIT 1),
                (SELECT r.colonia_id FROM public.reasignar_col_vieja v, col_nueva r
                  WHERE v.colonia_id = p.colonia_id AND r.colonia_id IS NOT NULL
                  ORDER BY r.g <-> ST_PointOnSurface(v.geom), r.i LIMIT 1)) AS colonia_id
  FROM cartografia.predio p LEFT JOIN mz_col mc ON mc.manzana_id = p.manzana_id
 WHERE p.colonia_id IS NOT NULL OR p.geom IS NOT NULL OR p.manzana_id IS NOT NULL;
ALTER TABLE public.reasignar_predio ADD PRIMARY KEY (predio_id);

COMMIT;

-- Paso 2 ---------------------------------------------------------------------------------------------------------
DO $$
BEGIN
    LOOP
        WITH lote AS (
            DELETE FROM public.reasignar_predio
             WHERE predio_id IN (SELECT predio_id FROM public.reasignar_predio ORDER BY predio_id LIMIT 2000)
            RETURNING predio_id, colonia_id)
        UPDATE cartografia.predio p SET colonia_id = l.colonia_id
          FROM lote l
         WHERE p.predio_id = l.predio_id AND p.colonia_id IS DISTINCT FROM l.colonia_id;
        COMMIT;
        EXIT WHEN NOT EXISTS (SELECT 1 FROM public.reasignar_predio);
    END LOOP;
END $$;

-- Paso 3 ---------------------------------------------------------------------------------------------------------
BEGIN;

UPDATE cartografia.tramo_calle t
   SET colonia_id = (SELECT c.colonia_id FROM cartografia.colonia c
                      WHERE c.colonia_id NOT IN (SELECT colonia_id FROM public.reasignar_col_vieja)
                        AND ST_DWithin(c.geom, t.geom, 0.0003) ORDER BY c.geom <-> t.geom LIMIT 1);

-- Si algo siguiera usando una colonia anterior, el DELETE falla y el paso 3 no cambia nada.
DELETE FROM cartografia.colonia c USING public.reasignar_col_vieja v WHERE c.colonia_id = v.colonia_id;
DROP TABLE public.reasignar_col_vieja, public.reasignar_predio;

REFRESH MATERIALIZED VIEW cartografia.mv_servicio_tramo_actual;
REFRESH MATERIALIZED VIEW cartografia.mv_servicios_predio;

SELECT (SELECT count(*) FROM cartografia.colonia) AS colonias,
       (SELECT count(*) FROM cartografia.predio WHERE colonia_id IS NULL) AS predios_sin_colonia,
       (SELECT count(*) FROM cartografia.tramo_calle WHERE colonia_id IS NULL) AS tramos_sin_colonia;

COMMIT;
