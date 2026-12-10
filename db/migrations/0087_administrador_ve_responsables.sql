-- =====================================================================
-- 0087 · El Administrador ve quién atendió y quién firmó el trámite
-- (MIG-18, #467; ADR-0011)
-- Desde la 0086 el ADM ve todos los trámites, pero las funciones de la
-- 0051 solo daban nombres a GES y DIR: el detalle le salía con «Gestor —»,
-- «Autorizó —» y un historial sin nombres. Se reemplazan igual que en la
-- 0051, con ADM en la condición. Nada más cambia: el ciudadano sigue
-- viendo solo el rol.
-- =====================================================================

CREATE OR REPLACE FUNCTION tramites.actores_eventos(p_tramite bigint)
RETURNS TABLE (evento_id bigint, rol text, nombre text, es_solicitante boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT e.evento_id, r.base,
           CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR', 'ADM')
                THEN nullif(coalesce(p.razon_social, concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)), '') END,
           e.usuario_id IS NOT NULL AND e.usuario_id = t.solicitante_id
      FROM tramites.tramite_evento e
      JOIN tramites.tramite t ON t.tramite_id = e.tramite_id
      LEFT JOIN seguridad.usuario u ON u.usuario_id = e.usuario_id
      LEFT JOIN seguridad.rol r ON r.rol_id = u.rol_id
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE e.tramite_id = p_tramite
     ORDER BY e.evento_id
$$;

CREATE OR REPLACE FUNCTION tramites.responsables_tramite(p_tramite bigint)
RETURNS TABLE (gestor text, director text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT nullif(coalesce(pg.razon_social, concat_ws(' ', pg.nombres, pg.apellido_paterno, pg.apellido_materno)), ''),
           nullif(coalesce(pd.razon_social, concat_ws(' ', pd.nombres, pd.apellido_paterno, pd.apellido_materno)), '')
      FROM tramites.tramite t
      LEFT JOIN seguridad.usuario ug ON ug.usuario_id = coalesce(t.asignado_a, t.atendido_por)
      LEFT JOIN padron.persona pg ON pg.persona_id = ug.persona_id
      LEFT JOIN seguridad.usuario ud ON ud.usuario_id = t.autorizado_por
      LEFT JOIN padron.persona pd ON pd.persona_id = ud.persona_id
     WHERE t.tramite_id = p_tramite AND seguridad.rol_actual() IN ('GES', 'DIR', 'ADM')
$$;
