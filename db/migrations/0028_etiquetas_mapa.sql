-- RF-MAP-02: un punto de etiqueta por región y por colonia, para Martin. Si el mapa rotula el
-- polígono, MapLibre repite el nombre en cada pedazo y en cada tesela.
CREATE VIEW cartografia.v_etiqueta AS
SELECT region_id * 2 AS etiqueta_id, 'region' AS tipo, nombre, ST_PointOnSurface(geom) AS geom
  FROM cartografia.region
UNION ALL
SELECT colonia_id * 2 + 1, 'colonia', nombre, ST_PointOnSurface(geom)
  FROM cartografia.colonia;
GRANT SELECT ON cartografia.v_etiqueta TO catastro_martin;
