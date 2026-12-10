-- EVE-9: el vecino colindante solo necesita saber qué predio y hasta cuándo se puede oponer.
-- El nombre de quien compra lo ve únicamente el dueño del predio. `vecino` le dice a la pantalla
-- cuál de los dos avisos mostrar. El folio sigue en la respuesta: es con lo que se opone
-- (POST /tramites/{folio}/oposicion) y no abre el trámite a quien no es parte.
DROP FUNCTION tramites.oposiciones_pendientes();

CREATE FUNCTION tramites.oposiciones_pendientes()
RETURNS TABLE (folio text, clave text, comprador text, plazo date, opuesta boolean, vecino boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.folio, p.clave_catastral::text,
           CASE WHEN d.dueno THEN concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social) END,
           o.plazo, o.opuesta_en IS NOT NULL, NOT d.dueno
      FROM tramites.oposicion o
      JOIN tramites.tramite t USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN padron.persona pe ON pe.persona_id = t.titular_id
     CROSS JOIN LATERAL (
           SELECT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                           WHERE pp.predio_id = tp.predio_id AND pp.persona_id = seguridad.persona_actual()
                             AND upper_inf(pp.vigencia)) AS dueno) d
     WHERE (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND o.a_favor IS NULL
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
     ORDER BY o.plazo
$$;
REVOKE EXECUTE ON FUNCTION tramites.oposiciones_pendientes() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.oposiciones_pendientes() TO catastro_app;
