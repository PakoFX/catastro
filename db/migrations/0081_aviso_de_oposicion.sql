-- EVE-12 (RF-MOV-02, RF-MOV-11): al abrir el plazo de oposición de un cambio de propietario, se avisa por correo a
-- quien se puede oponer y tiene cuenta: el dueño vigente del predio y el de un predio colindante (EVE-9). La cuenta
-- debe tener el correo verificado, no estar bloqueada ni de baja, y ver el predio en Mis predios: con su identidad
-- probada o con un predio vinculado. El comprador no recibe el aviso. Los dueños sin cuenta se saltan sin error.
CREATE FUNCTION tramites.correos_aviso_oposicion(p_tramite bigint)
RETURNS TABLE (correo text, clave text, plazo date, vecino boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.correo::text, p.clave_catastral::text, o.plazo,
           NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = p.predio_id AND pp.persona_id = u.persona_id AND upper_inf(pp.vigencia))
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN seguridad.usuario u ON u.correo_verificado_en IS NOT NULL AND u.estado NOT IN ('bloqueada', 'baja')
     WHERE t.tramite_id = p_tramite AND t.tipo = 'cambio_propietario'
       AND u.persona_id IS DISTINCT FROM t.titular_id AND u.usuario_id IS DISTINCT FROM t.solicitante_id
       AND tramites.puede_oponerse(p.predio_id, u.persona_id)
       AND (u.identidad_probada OR EXISTS (SELECT 1 FROM padron.predio_vinculado v WHERE v.persona_id = u.persona_id))
     ORDER BY u.correo
$$;
REVOKE EXECUTE ON FUNCTION tramites.correos_aviso_oposicion(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.correos_aviso_oposicion(bigint) TO catastro_app;
