-- #1158 (RF-MOV-03, RF-MOV-04, RF-PAG-09): el predio que resulta de una fusión y los lotes de una subdivisión nacían sin
-- predial: salían «al corriente», sin nada que pagar ni historial. Al autorizar reciben los bimestres del año en curso,
-- desde el que corre ese día.
--
-- Importe por bimestre: el mismo del padrón (Catastro.Datagen, Plan.Historial): 0.025 % del valor del suelo, mínimo $120.
-- Un predio exento no paga predial y no recibe renglones. Los bimestres que el predio ya tenía no se tocan.
--
-- Si se revierte la versión: los renglones ya generados se quedan y se pagan como cualquiera. Para quitar la función:
-- DROP FUNCTION padron.generar_predial(bigint) y volver a crear fn_historial_solo_sistema como en 0042.

-- Ninguna sesión inserta ni cambia el historial. La excepción es una función del dueño de la base (SECURITY DEFINER):
-- catastro_app no puede hacerse pasar por él, así que desde la API solo entra lo que calcula generar_predial.
CREATE OR REPLACE FUNCTION padron.fn_historial_solo_sistema() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> ''
       AND NOT (TG_OP = 'INSERT'
                AND current_user = (SELECT pg_get_userbyid(c.relowner) FROM pg_class c WHERE c.oid = TG_RELID)) THEN
        RAISE EXCEPTION 'el predial solo lo abona un pago confirmado' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;

-- Devuelve cuántos bimestres generó. Solo dentro de la autorización del Director: el trámite sigue por autorizar y los
-- predios resultantes ya están activos.
CREATE FUNCTION padron.generar_predial(p_tramite bigint) RETURNS int
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_hoy   date := catalogo.hoy();
    v_filas int;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' OR NOT EXISTS (
        SELECT 1 FROM tramites.tramite
         WHERE tramite_id = p_tramite AND tipo IN ('fusion', 'subdivision') AND estado = 'por_autorizar') THEN
        RAISE EXCEPTION 'el predial se genera al autorizar una fusión o subdivisión' USING ERRCODE = 'P0020';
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
REVOKE EXECUTE ON FUNCTION padron.generar_predial(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.generar_predial(bigint) TO catastro_app;
