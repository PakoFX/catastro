-- EVE-8 (RF-VIN-05): los predios se sugieren por la CURP o el RFC de la cuenta y se vinculan con el folio.
-- La sugerencia da datos mínimos (colonia, tipo y los últimos 4 dígitos de la clave) y no da acceso: para ver el predio
-- hay que vincularlo con el folio del último recibo (RF-VIN-02). No sugiere los predios que la cuenta ya ve, ni los de
-- un dueño que ya probó su identidad con otra cuenta.
CREATE FUNCTION padron.predios_sugeridos()
RETURNS TABLE (identificador text, colonia text, tipo_predio text, termina_en text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    WITH cuenta AS (
        SELECT pe.persona_id, coalesce(pe.curp::text, pe.curp_declarada::text) AS curp, coalesce(pe.rfc::text, pe.rfc_declarado::text) AS rfc
          FROM seguridad.usuario u JOIN padron.persona pe USING (persona_id)
         WHERE u.usuario_id = seguridad.usuario_actual() AND seguridad.rol_actual() IN ('CIU', 'MOR'))
    SELECT CASE WHEN dp.curp IS NOT NULL AND dp.curp = c.curp THEN c.curp ELSE c.rfc END,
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
REVOKE EXECUTE ON FUNCTION padron.predios_sugeridos() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.predios_sugeridos() TO catastro_app;
