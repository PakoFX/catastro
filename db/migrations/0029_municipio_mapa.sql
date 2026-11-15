-- RF-MAP-02: el zoom más alejado muestra solo el municipio. Su fila en cartografia.municipio es un
-- rectángulo (sirve para validar), así que el contorno visible es la unión de sus regiones (AGEB).
-- ponytail: vista simple, une 152 regiones por tesela; Martin solo la pide de z11 a z12 y cachea.
-- Vista materializada si algún día pesa.
CREATE VIEW cartografia.v_municipio_contorno AS
SELECT 1 AS contorno_id, m.nombre, ST_Multi(ST_Union(r.geom))::geometry(MultiPolygon, 4326) AS geom
  FROM cartografia.municipio m CROSS JOIN cartografia.region r
 GROUP BY m.nombre;
GRANT SELECT ON cartografia.v_municipio_contorno TO catastro_martin;

-- Etiqueta del municipio: centro de la ciudad (zona 01), no del rectángulo, que cae en el río.
CREATE OR REPLACE VIEW cartografia.v_etiqueta AS
SELECT region_id * 2 AS etiqueta_id, 'region' AS tipo, nombre, ST_PointOnSurface(geom) AS geom
  FROM cartografia.region
UNION ALL
SELECT colonia_id * 2 + 1, 'colonia', nombre, ST_PointOnSurface(geom)
  FROM cartografia.colonia
UNION ALL
SELECT 0, 'municipio', m.nombre, ST_Centroid(ST_Collect(r.geom))
  FROM cartografia.municipio m CROSS JOIN cartografia.region r
 WHERE r.zona = '01'
 GROUP BY m.nombre;
