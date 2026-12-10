-- EVE-6 (RF-MOR-03): seguir un predio ajeno ya no se traba cuando el predio cambia de dueño.
-- La lectura (`padron.predio_seguido`) exige que quien aceptó siga siendo dueño, pero la fila se quedaba en
-- 'aceptado' y el índice `seguimiento_uno_vivo` no dejaba pedirlo otra vez. Ahora la aceptación de quien ya no es
-- dueño pasa a 'retirado' al transmitir el predio y, por si el dueño cambió por otro camino, también al volver a pedir.
-- Las solicitudes pendientes se quedan: el dueño nuevo las ve y decide.

CREATE FUNCTION padron.retirar_seguimientos_de_exduenos(p_predio bigint) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    UPDATE padron.seguimiento s SET estado = 'retirado', decidido_en = now()
     WHERE s.predio_id = p_predio AND s.estado = 'aceptado'
       AND NOT EXISTS (SELECT 1 FROM seguridad.usuario d
                         JOIN padron.propietario_predio pp ON pp.persona_id = d.persona_id
                        WHERE d.usuario_id = s.decidido_por AND pp.predio_id = s.predio_id AND upper_inf(pp.vigencia))
$$;
REVOKE EXECUTE ON FUNCTION padron.retirar_seguimientos_de_exduenos(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.retirar_seguimientos_de_exduenos(bigint) TO catastro_app;

-- Al transmitir (la llama el cambio de propietario): los vínculos, igual que en la 0068, y los seguimientos.
CREATE OR REPLACE FUNCTION padron.quitar_vinculos_de_exduenos(p_predio bigint) RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    DELETE FROM padron.predio_vinculado v
     WHERE v.predio_id = p_predio
       AND NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.persona_id AND upper_inf(pp.vigencia))
       AND (NOT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                         WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.propietario_id AND upper_inf(pp.vigencia))
            OR EXISTS (SELECT 1 FROM padron.propietario_predio pp
                        WHERE pp.predio_id = v.predio_id AND pp.persona_id = v.persona_id));
    SELECT padron.retirar_seguimientos_de_exduenos(p_predio);
$$;

CREATE OR REPLACE FUNCTION padron.pedir_seguimiento(p_clave text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_predio bigint := (SELECT predio_id FROM cartografia.predio WHERE clave_catastral = p_clave AND estado <> 'baja');
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'MOR' OR seguridad.dueno_actual() IS NULL THEN
        RETURN 'Solo una persona moral o notaría validada puede seguir predios ajenos';
    END IF;
    IF v_predio IS NOT NULL THEN
        PERFORM padron.retirar_seguimientos_de_exduenos(v_predio);
    END IF;
    IF EXISTS (SELECT 1 FROM padron.seguimiento WHERE usuario_id = seguridad.usuario_actual() AND clave = p_clave AND estado IN ('pendiente', 'aceptado')) THEN
        RETURN 'Ya pediste seguir ese predio';
    END IF;
    IF (SELECT count(*) FROM padron.seguimiento WHERE usuario_id = seguridad.usuario_actual() AND creado_en > now() - interval '1 day') >= 20 THEN
        RETURN 'Llegaste al límite de 20 solicitudes por día';
    END IF;
    INSERT INTO padron.seguimiento (usuario_id, clave, predio_id, motivo)
    VALUES (seguridad.usuario_actual(), p_clave, v_predio, p_motivo);
    RETURN NULL;
END $$;
