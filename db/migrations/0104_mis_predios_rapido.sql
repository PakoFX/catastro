-- #688: «Mis predios» y las sugerencias de vinculación recorrían las tablas completas (184 mil predios, 142 mil
-- personas). Las políticas de `cartografia.predio` son varias y se unen con OR: así PostgreSQL no puede usar un
-- índice y las evalúa fila por fila.

-- 1) Los predios que la sesión del ciudadano o la persona moral podría ver. No da acceso: es solo la lista de
--    candidatos para buscar por llave primaria; RLS sigue decidiendo sobre cada uno. Refleja las políticas de SELECT
--    de `cartografia.predio` para CIU y MOR: si una cambia o se agrega otra, cambia también aquí.
CREATE FUNCTION cartografia.mis_predios_ids()
RETURNS SETOF bigint
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    -- predio_ciudadano
    SELECT pp.predio_id FROM padron.propietario_predio pp
     WHERE pp.persona_id = (SELECT seguridad.dueno_actual()) AND upper_inf(pp.vigencia)
    UNION
    -- predio_ciudadano_vinculado
    SELECT v.predio_id FROM padron.predio_vinculado v
     WHERE v.persona_id = (SELECT seguridad.persona_actual())
    UNION
    -- predio_alta_ver
    SELECT p.predio_id FROM cartografia.predio p
     WHERE p.estado = 'en_tramite' AND p.solicitado_por = (SELECT seguridad.usuario_actual())
    UNION
    -- predio_notaria
    SELECT ip.predio_id
      FROM seguridad.usuario u
      JOIN padron.instrumento_publico i ON i.notaria_id = u.notaria_id
      JOIN padron.instrumento_predio ip ON ip.instrumento_id = i.instrumento_id
     WHERE u.usuario_id = (SELECT seguridad.usuario_actual())
    UNION
    -- predio_seguido
    SELECT s.predio_id FROM padron.seguimiento s
     WHERE s.usuario_id = (SELECT seguridad.usuario_actual()) AND s.estado = 'aceptado'
$$;
REVOKE EXECUTE ON FUNCTION cartografia.mis_predios_ids() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cartografia.mis_predios_ids() TO catastro_app;

CREATE INDEX predio_solicitado_por_ix ON cartografia.predio (solicitado_por) WHERE estado = 'en_tramite';

-- 2) La vista expone `predio_id` (al final: los permisos y las demás columnas quedan igual).
CREATE OR REPLACE VIEW cartografia.v_mis_predios WITH (security_invoker = true) AS
SELECT f.uuid_publico, f.clave_catastral, f.colonia, f.calle_frente, f.numero_postal,
       f.superficie_m2, f.estado, f.al_corriente,
       ce.folio              AS cedula_folio,
       ce.fecha_vencimiento  AS cedula_vence,
       f.predio_id
FROM cartografia.v_predio_ficha f
LEFT JOIN tramites.cedula_catastral ce ON ce.predio_id = f.predio_id AND ce.estado = 'vigente';

-- 3) Igual que en la 0073, pero la CURP se compara en su tipo: convertida a texto no usaba `persona_curp_key`.
CREATE OR REPLACE FUNCTION padron.predios_sugeridos()
RETURNS TABLE (identificador text, colonia text, tipo_predio text, termina_en text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    WITH cuenta AS (
        SELECT pe.persona_id, coalesce(pe.curp, pe.curp_declarada) AS curp, coalesce(pe.rfc, pe.rfc_declarado) AS rfc
          FROM seguridad.usuario u JOIN padron.persona pe USING (persona_id)
         WHERE u.usuario_id = seguridad.usuario_actual() AND seguridad.rol_actual() IN ('CIU', 'MOR'))
    SELECT CASE WHEN dp.curp IS NOT NULL AND dp.curp = c.curp THEN c.curp::text ELSE c.rfc::text END,
           col.nombre, p.tipo_predio::text, right(p.clave_catastral, 4)
      FROM cuenta c
      JOIN padron.persona dp ON NOT dp.provisional AND (dp.curp = c.curp OR dp.rfc = c.rfc)
      JOIN padron.propietario_predio pp ON pp.persona_id = dp.persona_id AND upper_inf(pp.vigencia)
      JOIN cartografia.predio p ON p.predio_id = pp.predio_id AND p.estado <> 'baja'
      LEFT JOIN cartografia.colonia col ON col.colonia_id = p.colonia_id
     WHERE dp.persona_id IS DISTINCT FROM seguridad.dueno_actual()
       -- Si ese dueño ya probó su identidad con otra cuenta, a quien declara su CURP o RFC no se le sugiere nada.
       AND NOT EXISTS (SELECT 1 FROM seguridad.usuario o
                        WHERE o.persona_id = dp.persona_id AND o.identidad_probada AND o.usuario_id <> seguridad.usuario_actual())
       AND NOT EXISTS (SELECT 1 FROM padron.predio_vinculado v WHERE v.persona_id = c.persona_id AND v.predio_id = p.predio_id)
     ORDER BY col.nombre NULLS LAST, p.clave_catastral
     LIMIT 50
$$;
