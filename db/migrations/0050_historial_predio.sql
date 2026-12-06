-- =====================================================================
-- 0050 · Historial de cada predio: dueños y movimientos (RF-MOV-12)
-- Quién ve el predio lo decide el RLS de cartografia.predio: la API lo
-- resuelve ANTES con esa política y solo entonces llama a estas funciones
-- con su predio_id (mismo patrón que tramites.motivo_no_cambio). Son
-- SECURITY DEFINER porque el ciudadano no ve los trámites ajenos (política
-- tramite_ver) ni las personas de otros dueños. Regresan los datos crudos
-- con dos marcas; qué se le muestra al ciudadano (nombre abreviado, folio
-- solo en lo suyo, de lo ajeno solo lo emitido) es regla de
-- Catastro.Core (ReglasHistorial), con sus pruebas.
-- =====================================================================

-- El índice por predio de 0001 solo cubre a los dueños vigentes; el historial lee también a los anteriores.
CREATE INDEX propietario_predio_historial_ix ON padron.propietario_predio (predio_id);

-- Dueños, vigentes y anteriores. `hasta` es el día en que dejó de serlo (NULL = sigue siendo dueño).
CREATE FUNCTION padron.duenos_predio(p_predio bigint)
RETURNS TABLE (nombres text, apellido_paterno text, apellido_materno text, razon_social text, porcentaje numeric,
               desde date, hasta date, folio text, es_quien_consulta boolean, tramite_propio boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social, pp.porcentaje,
           lower(pp.vigencia), upper(pp.vigencia), t.folio,
           pp.persona_id IS NOT DISTINCT FROM seguridad.persona_actual(),
           coalesce(t.solicitante_id = seguridad.usuario_actual(), false)
      FROM padron.propietario_predio pp
      JOIN padron.persona pe ON pe.persona_id = pp.persona_id
      LEFT JOIN tramites.tramite t ON t.tramite_id = pp.tramite_id
     WHERE pp.predio_id = p_predio
     ORDER BY upper_inf(pp.vigencia) DESC, upper(pp.vigencia) DESC, pp.porcentaje DESC, pp.vinculo_id
$$;

-- Movimientos catastrales del predio (no la cédula, la constancia ni el predial). `rol`: objeto, origen o
-- resultado (fusión y subdivisión). `resuelto_en`: cuándo terminó, si ya terminó.
CREATE FUNCTION padron.movimientos_predio(p_predio bigint)
RETURNS TABLE (tipo text, estado text, rol text, solicitado_en timestamptz, resuelto_en timestamptz, folio text,
               tramite_propio boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.tipo::text, t.estado::text, tp.rol, t.fecha_solicitud,
           CASE WHEN t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado')
                THEN (SELECT max(e.creado_en) FROM tramites.tramite_evento e WHERE e.tramite_id = t.tramite_id) END,
           t.folio,
           t.solicitante_id = seguridad.usuario_actual()
      FROM tramites.tramite_predio tp
      JOIN tramites.tramite t ON t.tramite_id = tp.tramite_id
     WHERE tp.predio_id = p_predio
       AND t.tipo IN ('alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja', 'cambio_zona')
     ORDER BY t.fecha_solicitud DESC, t.tramite_id DESC
$$;

REVOKE ALL ON FUNCTION padron.duenos_predio(bigint), padron.movimientos_predio(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.duenos_predio(bigint), padron.movimientos_predio(bigint) TO catastro_app;
