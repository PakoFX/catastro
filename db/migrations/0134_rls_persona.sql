-- #812 (ERS §3.2): la CURP, el RFC y el nombre de cada persona también los cuida la base. Las funciones SECURITY
-- DEFINER corren como la dueña de la tabla y no pasan por aquí.

-- Las personas que la sesión de un ciudadano o persona moral necesita ver. Es la lista que usa la política de abajo.
CREATE FUNCTION padron.personas_visibles() RETURNS SETOF bigint
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    WITH yo AS (SELECT seguridad.persona_actual() AS persona_id),
         mios AS (SELECT t.tramite_id, t.titular_id, t.transmite_id, t.asignado_a
                    FROM tramites.tramite t WHERE t.solicitante_id = (SELECT seguridad.usuario_actual()))
    SELECT persona_id FROM yo
    UNION -- su representante
    SELECT p.representante_id FROM padron.persona p JOIN yo USING (persona_id) WHERE p.representante_id IS NOT NULL
    UNION -- los dueños de los predios que puede ver
    SELECT pp.persona_id FROM padron.propietario_predio pp
     WHERE pp.predio_id IN (SELECT cartografia.mis_predios_ids()) AND upper_inf(pp.vigencia)
    UNION -- en sus trámites: a nombre de quién van y quién vende
    SELECT titular_id FROM mios
    UNION
    SELECT transmite_id FROM mios WHERE transmite_id IS NOT NULL
    UNION -- quién lleva el caso y quién revisó sus documentos
    SELECT u.persona_id FROM mios JOIN seguridad.usuario u ON u.usuario_id = mios.asignado_a
    UNION
    SELECT u.persona_id FROM mios JOIN tramites.documento d USING (tramite_id)
      JOIN tramites.documento_revision r USING (documento_id) JOIN seguridad.usuario u ON u.usuario_id = r.revisado_por
    UNION -- quién se opuso
    SELECT x.persona_id FROM mios JOIN tramites.oposicion_presentada x USING (tramite_id)
$$;
REVOKE EXECUTE ON FUNCTION padron.personas_visibles() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.personas_visibles() TO catastro_app;

-- Entrar y registrarse buscan por CURP o RFC antes de tener sesión. Solo regresa ids: ni nombres ni la otra clave.
-- `probada`: la clave es la del padrón; si no, es la que una cuenta declaró sin probar.
CREATE FUNCTION padron.buscar_persona(p_curp text, p_rfc text)
RETURNS TABLE (persona_id bigint, probada boolean, provisional boolean, fisica boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT p.persona_id, true, p.provisional, p.tipo_persona = 'fisica' FROM padron.persona p
     WHERE p.curp = p_curp::char(18) OR p.rfc = p_rfc
    UNION ALL
    SELECT p.persona_id, false, p.provisional, p.tipo_persona = 'fisica' FROM padron.persona p
     WHERE p.curp_declarada = p_curp::char(18) OR p.rfc_declarado = p_rfc
$$;
REVOKE EXECUTE ON FUNCTION padron.buscar_persona(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.buscar_persona(text, text) TO catastro_app;

-- El registro y quien pide un trámite a nombre de otro crean personas provisionales: lo declarado, sin probar.
CREATE FUNCTION padron.crear_persona_provisional(
    p_tipo text, p_nombres text, p_paterno text, p_materno text, p_razon text, p_representante bigint, p_curp text, p_rfc text)
RETURNS bigint
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, razon_social, representante_id,
                                provisional, curp_declarada, rfc_declarado)
    VALUES (p_tipo::catalogo.tipo_persona, p_nombres, p_paterno, p_materno, p_razon, p_representante, true, p_curp, p_rfc)
    RETURNING persona_id
$$;
REVOKE EXECUTE ON FUNCTION padron.crear_persona_provisional(text, text, text, text, text, bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.crear_persona_provisional(text, text, text, text, text, bigint, text, text) TO catastro_app;

-- Vincular un predio: el nombre que declaró esta cuenta y el del padrón, solo si declaró la CURP de ese dueño.
CREATE FUNCTION padron.declaro_ser(p_propietario bigint) RETURNS TABLE (declarado text, padron text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT concat_ws(' ', d.nombres, d.apellido_paterno, d.apellido_materno), concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)
      FROM seguridad.usuario u
      JOIN padron.persona d ON d.persona_id = u.persona_id AND d.provisional
      JOIN padron.persona p ON p.persona_id = p_propietario AND p.curp = d.curp_declarada
     WHERE u.usuario_id = seguridad.usuario_actual() AND NOT u.identidad_probada
$$;
REVOKE EXECUTE ON FUNCTION padron.declaro_ser(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.declaro_ser(bigint) TO catastro_app;

ALTER TABLE padron.persona ENABLE ROW LEVEL SECURITY;

-- Rol y lista como subconsultas: se evalúan una vez por consulta, no por renglón (142 mil).
CREATE POLICY persona_personal ON padron.persona FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('GES', 'DIR', 'ADM'));
CREATE POLICY persona_visible ON padron.persona FOR SELECT
    USING ((SELECT seguridad.rol_actual()) IN ('CIU', 'MOR') AND persona_id IN (SELECT padron.personas_visibles()));
-- El worker (PgSistema): recibos, documentos y RENAPO. Una petición sin sesión no ve nada.
CREATE POLICY persona_sistema ON padron.persona FOR SELECT
    USING (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si');

-- Escriben el Administrador (altas del personal y corrección del nombre) y el sistema (RENAPO y las cuentas demo).
-- Lo demás pasa por funciones: registro, prueba de identidad y movimientos.
CREATE POLICY persona_alta ON padron.persona FOR INSERT
    WITH CHECK ((SELECT seguridad.rol_actual()) = 'ADM'
                OR (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si'));
CREATE POLICY persona_cambio ON padron.persona FOR UPDATE
    USING ((SELECT seguridad.rol_actual()) = 'ADM'
           OR (coalesce((SELECT seguridad.rol_actual()), '') = '' AND current_setting('app.sistema', true) = 'si'));
