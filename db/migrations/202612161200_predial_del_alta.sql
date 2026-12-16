-- #1168 (RF-MOV-01, RF-PAG-09): el predio de un alta también nacía sin predial: salía «al corriente» y sin nada que pagar.
-- Al autorizarla recibe los bimestres del año, desde el que corre ese día, con la misma regla de la fusión y la
-- subdivisión (202612161100). Solo cambia el tipo de trámite que admite; lo demás es el texto de esa migración.
-- Las altas ya autorizadas no cambian: no se le cobra a nadie de forma retroactiva.
--
-- Si se revierte la versión: los renglones ya generados se quedan y la API anterior funciona con esta función.

CREATE OR REPLACE FUNCTION padron.generar_predial(p_tramite bigint) RETURNS int
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_hoy   date := catalogo.hoy();
    v_filas int;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' OR NOT EXISTS (
        SELECT 1 FROM tramites.tramite
         WHERE tramite_id = p_tramite AND tipo IN ('alta', 'fusion', 'subdivision') AND estado = 'por_autorizar') THEN
        RAISE EXCEPTION 'el predial se genera al autorizar un alta, fusión o subdivisión' USING ERRCODE = 'P0020';
    END IF;
    INSERT INTO padron.historial_predial (predio_id, ejercicio, periodo, importe_base)
    SELECT p.predio_id, extract(year FROM v_hoy)::smallint, b.periodo,
           greatest(round(coalesce(p.superficie_m2 * vs.valor_m2, 0) * 0.00025, 2), 120)
      FROM (SELECT DISTINCT op.predio_id
              FROM tramites.orden_trabajo o JOIN tramites.ot_predio op USING (ot_id)
             WHERE o.tramite_id = p_tramite AND op.rol = 'resultado') r
      JOIN cartografia.predio p USING (predio_id)
      LEFT JOIN cartografia.valor_suelo vs ON vs.tramo_id = p.tramo_frente_id AND vs.vigencia @> v_hoy
     CROSS JOIN generate_series((extract(month FROM v_hoy)::int + 1) / 2, 6) AS b(periodo)
     WHERE p.estado = 'activo' AND NOT p.exento
    ON CONFLICT (predio_id, ejercicio, periodo) DO NOTHING;
    GET DIAGNOSTICS v_filas = ROW_COUNT;
    RETURN v_filas;
END $$;
