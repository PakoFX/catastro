-- #619: al validar una identidad que ya es de otra cuenta, si esa cuenta está dada de baja se dice así y cómo seguir
-- (pedir la reactivación, #592). Igual que en 0083 salvo el mensaje.
CREATE OR REPLACE FUNCTION seguridad.probar_identidad(p_usuario bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v padron.persona;
    v_destino bigint;
    v_rep bigint;
BEGIN
    -- Cada quien prueba lo suyo (con su recibo); lo de otro, solo el Gestor que revisó o el Director que autoriza.
    IF NOT coalesce(seguridad.rol_actual() IN ('GES', 'DIR') AND p_usuario <> seguridad.usuario_actual()
                    OR seguridad.rol_actual() = 'CIU' AND p_usuario = seguridad.usuario_actual(), false) THEN
        RAISE EXCEPTION 'no te toca probar esa identidad' USING ERRCODE = 'P0020';
    END IF;
    SELECT p.* INTO v FROM seguridad.usuario u JOIN padron.persona p USING (persona_id)
     WHERE u.usuario_id = p_usuario FOR UPDATE OF u, p;
    -- RF-CTA-05: la CURP de la persona física (o del representante de la moral) que RENAPO niega no se prueba.
    IF EXISTS (SELECT 1 FROM padron.persona f
                 JOIN seguridad.consulta_curp c ON c.curp = coalesce(f.curp, f.curp_declarada)
                WHERE f.persona_id = coalesce(v.representante_id, v.persona_id)
                  AND c.resultado IN ('no_encontrada', 'dada_de_baja')) THEN
        RETURN 'RENAPO no reconoce esa CURP o está dada de baja; la persona debe corregirla antes de validar';
    END IF;
    IF v.provisional THEN
        SELECT persona_id INTO v_destino FROM padron.persona
         WHERE tipo_persona = v.tipo_persona
           AND CASE WHEN v.tipo_persona = 'fisica' THEN curp = v.curp_declarada ELSE rfc = v.rfc_declarado END
           FOR UPDATE;
        IF v_destino IS NULL THEN
            -- El representante también deja de ser provisional; si ya está en el padrón, se usa ese.
            IF v.tipo_persona = 'moral' THEN
                SELECT coalesce(f.persona_id, r.persona_id) INTO v_rep
                  FROM padron.persona r LEFT JOIN padron.persona f ON f.curp = r.curp_declarada
                 WHERE r.persona_id = v.representante_id;
                UPDATE padron.persona SET provisional = false, curp = curp_declarada
                 WHERE persona_id = v_rep AND provisional;
            END IF;
            UPDATE padron.persona
               SET provisional = false, curp = curp_declarada, representante_id = coalesce(v_rep, representante_id),
                   rfc = CASE WHEN EXISTS (SELECT 1 FROM padron.persona o WHERE o.rfc = v.rfc_declarado) THEN NULL ELSE rfc_declarado END
             WHERE persona_id = v.persona_id;
        ELSIF EXISTS (SELECT 1 FROM seguridad.usuario WHERE persona_id = v_destino AND estado <> 'baja') THEN
            RETURN 'Ya hay una cuenta con esa identidad; hay que entrar con ella o recuperarla';
        ELSIF EXISTS (SELECT 1 FROM seguridad.usuario WHERE persona_id = v_destino) THEN
            RETURN 'Esa identidad es de una cuenta dada de baja; la persona debe pedir que la reactiven con el correo de esa cuenta';
        ELSE
            UPDATE seguridad.usuario SET persona_id = v_destino WHERE usuario_id = p_usuario;
            UPDATE tramites.tramite SET titular_id = v_destino WHERE titular_id = v.persona_id;
            UPDATE padron.predio_vinculado SET persona_id = v_destino WHERE persona_id = v.persona_id;
        END IF;
    END IF;
    UPDATE seguridad.usuario SET identidad_probada = true WHERE usuario_id = p_usuario;
    RETURN NULL;
END $$;
