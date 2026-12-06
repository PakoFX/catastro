-- =====================================================================
-- 0048 · Prescripción del predial (RF-PAG-09, RF-40)
-- Del predial que no se pagó solo se cobran los últimos 5 años: los 30
-- bimestres más recientes contando el actual, de hoy hacia atrás. Lo más
-- viejo prescribe: no cuenta como adeudo, no se cobra y no detiene ningún
-- movimiento. No se borra ni se cambia ningún dato: el historial lo sigue
-- guardando y el ciudadano lo ve como «prescrito».
-- =====================================================================

-- 1) La regla, en un solo lugar. La misma que ReglasRecibos.Prescrito en Catastro.Core (mismos casos de prueba).
CREATE FUNCTION padron.predial_prescrito(
    p_ejercicio int,
    p_periodo   int,
    p_hoy       date DEFAULT (now() AT TIME ZONE 'America/Mexico_City')::date
) RETURNS boolean LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT (extract(year FROM p_hoy)::int * 6 + (extract(month FROM p_hoy)::int - 1) / 2)
         - (p_ejercicio * 6 + p_periodo - 1) >= 30
$$;
GRANT EXECUTE ON FUNCTION padron.predial_prescrito(int, int, date) TO catastro_app;

-- 2) El adeudo de la ficha y de «mis predios» ya no suma lo prescrito. La vista materializada no se puede
--    reemplazar: se borra con las dos vistas que la leen y se vuelven a crear igual (0026 y 0002).
--    Un bimestre prescribe al cambiar de bimestre; la vista lo refleja en su siguiente refresco
--    (auditoria.refrescar_vistas, al pagar y al cargar el lote de Tesorería).
DROP VIEW cartografia.v_mis_predios;
DROP VIEW cartografia.v_predio_ficha;
DROP MATERIALIZED VIEW padron.mv_adeudo_predio;

CREATE MATERIALIZED VIEW padron.mv_adeudo_predio AS
SELECT h.predio_id,
       coalesce(sum(h.saldo) FILTER (WHERE NOT x.prescrito), 0)                 AS saldo_total,
       count(*) FILTER (WHERE h.saldo > 0 AND NOT x.prescrito)                  AS periodos_con_adeudo,
       min(h.ejercicio) FILTER (WHERE h.saldo > 0 AND NOT x.prescrito)          AS primer_ejercicio_adeudo,
       max(h.fecha_pago)                                                        AS ultimo_pago,
       coalesce(bool_and(h.saldo <= 0) FILTER (WHERE NOT x.prescrito), true)    AS al_corriente
FROM padron.historial_predial h
CROSS JOIN LATERAL (SELECT padron.predial_prescrito(h.ejercicio, h.periodo) AS prescrito) x
GROUP BY h.predio_id;

CREATE UNIQUE INDEX mv_adeudo_predio_pk ON padron.mv_adeudo_predio (predio_id);   -- requerido para REFRESH CONCURRENTLY

CREATE VIEW cartografia.v_predio_ficha WITH (security_invoker = true) AS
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

CREATE VIEW cartografia.v_mis_predios WITH (security_invoker = true) AS
SELECT f.uuid_publico, f.clave_catastral, f.colonia, f.calle_frente, f.numero_postal,
       f.superficie_m2, f.estado, f.al_corriente,
       ce.folio              AS cedula_folio,
       ce.fecha_vencimiento  AS cedula_vence
FROM cartografia.v_predio_ficha f
LEFT JOIN tramites.cedula_catastral ce ON ce.predio_id = f.predio_id AND ce.estado = 'vigente';

-- Los mismos permisos que tenían (0005).
GRANT SELECT, INSERT, UPDATE ON padron.mv_adeudo_predio, cartografia.v_predio_ficha, cartografia.v_mis_predios TO catastro_app;

-- 3) Lo prescrito no detiene fusión, subdivisión, baja (0036) ni cambio de propietario (0036).
CREATE OR REPLACE FUNCTION cartografia.motivo_no_movimiento(p_tipo text, p_predios bigint[])
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN p_tipo = 'fusion' AND count(*) < 2 THEN 'Elige al menos dos predios para fusionar'
        WHEN p_tipo = 'subdivision' AND count(*) <> 1 THEN 'Se subdivide un predio a la vez'
        WHEN p_tipo = 'baja' AND count(*) <> 1 THEN 'Se da de baja un predio a la vez'
        WHEN count(*) <> cardinality(p_predios) OR bool_or(p.estado <> 'activo')
            THEN 'Todos los predios deben estar activos'
        WHEN tramites.cambio_en_curso(p_predios) THEN 'Hay un cambio de propietario en curso'
        WHEN p_tipo <> 'baja' AND bool_or(p.geom IS NULL) THEN 'Todos los predios deben estar trazados'
        WHEN p_tipo = 'fusion' AND count(DISTINCT p.manzana_id) > 1 THEN 'Los predios deben estar en la misma manzana'
        WHEN p_tipo = 'fusion'
         AND ST_NumGeometries(ST_Union(ST_Buffer(ST_Transform(p.geom, 32615), 0.01))) > 1
            THEN 'Los predios no colindan'
        WHEN p_tipo = 'fusion' AND count(DISTINCT (
                SELECT string_agg(pp.persona_id || ':' || pp.porcentaje, ',' ORDER BY pp.persona_id)
                  FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))) > 1
            THEN 'Los predios deben tener los mismos propietarios'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h
                      WHERE h.predio_id = ANY (p_predios) AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo))
            THEN 'Hay predial pendiente; ponte al corriente antes del movimiento'
    END
      FROM cartografia.predio p
     WHERE p.predio_id = ANY (p_predios)
$$;

CREATE OR REPLACE FUNCTION tramites.motivo_no_cambio(p_tramite bigint) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE
        WHEN p.predio_id IS NULL THEN 'La clave no está en el padrón: si la escritura ya está a su nombre debe pedir un alta; rechaza la escritura con ese motivo'
        WHEN p.estado <> 'activo' THEN 'El predio no está activo'
        WHEN NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))
            THEN 'El predio no tiene propietario registrado'
        WHEN t.porcentaje < 100 AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                                                 WHERE pp.predio_id = p.predio_id AND pp.persona_id = t.transmite_id
                                                   AND upper_inf(pp.vigencia) AND pp.porcentaje >= t.porcentaje)
            THEN 'Quien transmite no es dueño vigente de ese porcentaje'
        WHEN tramites.cambio_en_curso(ARRAY[p.predio_id], t.tramite_id)
          OR EXISTS (SELECT 1 FROM tramites.tramite o JOIN tramites.tramite_predio tp USING (tramite_id)
                      WHERE tp.predio_id = p.predio_id AND o.tipo IN ('fusion', 'subdivision', 'baja')
                        AND o.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado'))
            THEN 'El predio ya tiene un movimiento en curso'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h
                      WHERE h.predio_id = p.predio_id AND h.saldo > 0 AND NOT padron.predial_prescrito(h.ejercicio, h.periodo))
            THEN 'Hay predial pendiente'
    END
      FROM tramites.tramite t
      LEFT JOIN tramites.tramite_predio x USING (tramite_id)
      LEFT JOIN cartografia.predio p ON p.predio_id = x.predio_id
     WHERE t.tramite_id = p_tramite
$$;
