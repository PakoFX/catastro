-- =====================================================================
-- 0026 · Cambio de zona de un predio
-- Ventanilla propone urbana/suburbana/rural para UN predio y el Director
-- autoriza. La zona de la región sigue igual; el predio guarda su propia
-- zona y todo lo que la lee usa coalesce(predio, región).
-- =====================================================================

-- 1) Zona propia del predio (NULL = la de su región) y la propuesta en la orden.
ALTER TABLE cartografia.predio ADD COLUMN tipo_zona catalogo.tipo_zona;
ALTER TABLE tramites.orden_trabajo
    ADD COLUMN tipo_zona   catalogo.tipo_zona,
    ADD COLUMN motivo_zona text,
    ADD CONSTRAINT zona_completa CHECK ((tipo_zona IS NULL) = (motivo_zona IS NULL));

-- 2) La ficha muestra la zona vigente del predio.
CREATE OR REPLACE VIEW cartografia.v_predio_ficha WITH (security_invoker = true) AS
SELECT p.predio_id,
       p.uuid_publico,
       p.clave_catastral,
       p.estado,
       p.tipo_predio,
       p.uso,
       p.tipo_registro,
       p.exento,
       p.superficie_m2,
       p.superficie_calc_m2,
       r.zona, r.numero AS region_numero, coalesce(p.tipo_zona, r.tipo_zona) AS tipo_zona,
       z.numero         AS manzana_numero,
       c.nombre         AS colonia,
       c.codigo_postal,
       ca.nombre        AS calle_frente,
       p.numero_postal,
       vs.valor_m2      AS valor_suelo_m2,
       coalesce(vs.autorizado, false) AS valor_autorizado,
       t.persona_id     AS titular_id,
       t.nombre_titular,
       t.copropietarios,
       coalesce(a.saldo_total, 0)     AS saldo_predial,
       coalesce(a.al_corriente, true) AS al_corriente
FROM cartografia.predio p
LEFT JOIN cartografia.manzana z      ON z.manzana_id = p.manzana_id
LEFT JOIN cartografia.region r       ON r.region_id = z.region_id
LEFT JOIN cartografia.colonia c      ON c.colonia_id = p.colonia_id
LEFT JOIN cartografia.tramo_calle tc ON tc.tramo_id = p.tramo_frente_id
LEFT JOIN cartografia.calle ca       ON ca.calle_id = tc.calle_id
LEFT JOIN cartografia.valor_suelo vs ON vs.tramo_id = p.tramo_frente_id
                                    AND vs.vigencia @> current_date
LEFT JOIN LATERAL (                      -- titular = mayor porcentaje vigente (regla del PDF)
    SELECT pp.persona_id,
           coalesce(pe.razon_social,
                    concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno)) AS nombre_titular,
           count(*) OVER () - 1 AS copropietarios
    FROM padron.propietario_predio pp
    JOIN padron.persona pe ON pe.persona_id = pp.persona_id
    WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia)
    ORDER BY pp.porcentaje DESC, pp.vinculo_id
    LIMIT 1
) t ON true
LEFT JOIN padron.mv_adeudo_predio a  ON a.predio_id = p.predio_id;

-- 3) Estadísticas por zona con la zona vigente del predio.
DROP MATERIALIZED VIEW cartografia.mv_servicios_predio;
CREATE MATERIALIZED VIEW cartografia.mv_servicios_predio AS
SELECT p.predio_id, p.colonia_id, co.nombre AS colonia, tc.calle_id, ca.nombre AS calle,
       coalesce(p.tipo_zona, r.tipo_zona) AS tipo_zona, p.uso,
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
GRANT SELECT ON cartografia.mv_servicios_predio TO catastro_app;
