-- Estadísticas del Director (RF-EST-01..03): una fila por predio activo con sus servicios
-- vigentes, para filtrar por zona y uso y agregar al consultar (miles de filas, no millones).
-- Reemplaza las vistas ya agregadas por calle y por colonia, que no se podían filtrar.
DROP MATERIALIZED VIEW cartografia.mv_servicios_calle;
DROP MATERIALIZED VIEW cartografia.mv_servicios_colonia;

CREATE MATERIALIZED VIEW cartografia.mv_servicios_predio AS
SELECT p.predio_id, p.colonia_id, co.nombre AS colonia, tc.calle_id, ca.nombre AS calle,
       r.tipo_zona, p.uso,
       coalesce(array_agg(s.servicio ORDER BY s.servicio) FILTER (WHERE s.disponible), '{}') AS servicios
  FROM cartografia.predio p
  JOIN cartografia.tramo_calle tc ON tc.tramo_id = p.tramo_frente_id
  JOIN cartografia.calle ca ON ca.calle_id = tc.calle_id
  LEFT JOIN cartografia.colonia co ON co.colonia_id = p.colonia_id
  LEFT JOIN cartografia.manzana z ON z.manzana_id = p.manzana_id
  LEFT JOIN cartografia.region r ON r.region_id = z.region_id
  LEFT JOIN cartografia.mv_servicio_tramo_actual s ON s.tramo_id = tc.tramo_id
 WHERE p.estado = 'activo' AND p.nivel = '00'
 GROUP BY p.predio_id, co.nombre, tc.calle_id, ca.nombre, r.tipo_zona;

CREATE UNIQUE INDEX mv_servicios_predio_pk ON cartografia.mv_servicios_predio (predio_id);
GRANT SELECT ON cartografia.mv_servicios_predio TO catastro_app;  -- la API solo la sirve a DIR y ANA

-- CREATE OR REPLACE conserva dueño y permisos, pero no SECURITY DEFINER: se repite (0005).
CREATE OR REPLACE FUNCTION auditoria.refrescar_vistas(p_grupo text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    IF p_grupo IN ('predial', 'todo') THEN
        REFRESH MATERIALIZED VIEW CONCURRENTLY padron.mv_adeudo_predio;
    END IF;
    IF p_grupo IN ('servicios', 'todo') THEN
        REFRESH MATERIALIZED VIEW CONCURRENTLY cartografia.mv_servicio_tramo_actual;
        REFRESH MATERIALIZED VIEW CONCURRENTLY cartografia.mv_servicios_predio;
    END IF;
END $$;
