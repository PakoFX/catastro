-- #1000: el visor del personal pinta cada tramo de calle por su valor de suelo vigente y por sus servicios básicos.
-- Martin la publica como «valores_calle» (infra/martin/config.yaml). Solo trae lo que ya es público en la tabla de
-- valores (valor por m² autorizado y vigente) y qué servicios tiene la calle; nada de predios ni de personas.
--   valor_m2  valor autorizado que rige hoy (NULL si el tramo no tiene)
--   basicos   cuántos de los 4 servicios básicos tiene: agua potable, drenaje, energía eléctrica y pavimento
--   servicios los servicios disponibles, separados por coma (para el detalle al tocar la calle)
CREATE VIEW cartografia.v_tramo_valor_servicios AS
SELECT t.tramo_id,
       c.nombre,
       col.nombre AS colonia,
       (SELECT v.valor_m2::float8
          FROM cartografia.valor_suelo v
         WHERE v.tramo_id = t.tramo_id AND v.autorizado AND v.vigencia @> catalogo.hoy()
         LIMIT 1) AS valor_m2,
       (SELECT count(*)::int
          FROM cartografia.mv_servicio_tramo_actual s
         WHERE s.tramo_id = t.tramo_id AND s.disponible
           AND s.servicio IN ('agua_potable', 'drenaje_sanitario', 'energia_electrica', 'pavimento')) AS basicos,
       (SELECT string_agg(s.servicio::text, ',' ORDER BY s.servicio::text)
          FROM cartografia.mv_servicio_tramo_actual s
         WHERE s.tramo_id = t.tramo_id AND s.disponible) AS servicios,
       t.geom
  FROM cartografia.tramo_calle t
  JOIN cartografia.calle c USING (calle_id)
  LEFT JOIN cartografia.colonia col USING (colonia_id);

GRANT SELECT ON cartografia.v_tramo_valor_servicios TO catastro_martin;
