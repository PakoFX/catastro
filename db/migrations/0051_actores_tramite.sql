-- =====================================================================
-- 0051 · Quién hizo cada paso del trámite, y su Gestor y Director
-- (tarea 6 de docs/pendientes.md, puntos 2 y 4 del profe)
-- La base ya guarda quién movió cada estado (tramite_evento.usuario_id),
-- quién lleva el caso (asignado_a, atendido_por) y quién firmó
-- (autorizado_por); faltaba poder leerlo. Mismo patrón que 0050: quién ve
-- el trámite lo decide el RLS de tramites.tramite, la API lo resuelve
-- ANTES y solo entonces llama a estas funciones con su tramite_id. Son
-- SECURITY DEFINER porque el ciudadano no ve las filas del personal en
-- seguridad.usuario ni en padron.persona.
-- El nombre de una persona solo sale si quien consulta es del personal que
-- atiende trámites (GES o DIR); a los demás se les da el rol, y la
-- etiqueta que se muestra («Gestor», «Sistema»…) es regla de
-- Catastro.Core (ReglasActores).
-- =====================================================================

-- Un renglón por evento del trámite. `rol`: el rol base de quien lo hizo (NULL = el sistema).
CREATE FUNCTION tramites.actores_eventos(p_tramite bigint)
RETURNS TABLE (evento_id bigint, rol text, nombre text, es_solicitante boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT e.evento_id, r.base,
           CASE WHEN seguridad.rol_actual() IN ('GES', 'DIR')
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

-- El Gestor del caso (quien lo lleva o, si ya lo soltó, el último que lo atendió) y el Director que firmó.
-- Solo con nombre para GES y DIR; a los demás, NULL.
CREATE FUNCTION tramites.responsables_tramite(p_tramite bigint)
RETURNS TABLE (gestor text, director text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT nullif(coalesce(pg.razon_social, concat_ws(' ', pg.nombres, pg.apellido_paterno, pg.apellido_materno)), ''),
           nullif(coalesce(pd.razon_social, concat_ws(' ', pd.nombres, pd.apellido_paterno, pd.apellido_materno)), '')
      FROM tramites.tramite t
      LEFT JOIN seguridad.usuario ug ON ug.usuario_id = coalesce(t.asignado_a, t.atendido_por)
      LEFT JOIN padron.persona pg ON pg.persona_id = ug.persona_id
      LEFT JOIN seguridad.usuario ud ON ud.usuario_id = t.autorizado_por
      LEFT JOIN padron.persona pd ON pd.persona_id = ud.persona_id
     WHERE t.tramite_id = p_tramite AND seguridad.rol_actual() IN ('GES', 'DIR')
$$;

REVOKE ALL ON FUNCTION tramites.actores_eventos(bigint), tramites.responsables_tramite(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.actores_eventos(bigint), tramites.responsables_tramite(bigint) TO catastro_app;
