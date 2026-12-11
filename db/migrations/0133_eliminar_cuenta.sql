-- #837: el ciudadano y la persona moral eliminan su propia cuenta, y después pueden registrarse otra vez con los mismos
-- datos. Es distinto de la baja del Administrador (MIG-5, #592), que se puede reactivar: la cuenta eliminada no vuelve.
-- - La fila se queda (la bitácora, los trámites y los recibos la nombran), pero suelta lo que la identifica: el correo
--   cambia, la contraseña y el TOTP dejan de servir y ya no aparta su persona del padrón.
-- - Lo del padrón se queda con la persona (predios, recibos, trámites terminados): si se registra otra vez y prueba su
--   identidad, la cuenta nueva se une a esa misma persona.

ALTER TABLE seguridad.usuario
    ADD COLUMN eliminada_en timestamptz,
    ADD CONSTRAINT eliminada_de_baja CHECK (eliminada_en IS NULL OR estado = 'baja');

-- Una persona del padrón tiene una sola cuenta viva; las eliminadas por su dueño ya no la apartan.
ALTER TABLE seguridad.usuario DROP CONSTRAINT usuario_persona_id_key;
CREATE UNIQUE INDEX usuario_persona_viva_key ON seguridad.usuario (persona_id) WHERE eliminada_en IS NULL;

-- Elimina la cuenta de quien hace la petición. Devuelve por qué no se puede, o NULL si quedó eliminada.
CREATE FUNCTION seguridad.eliminar_cuenta(p_usuario bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v seguridad.usuario;
    v_folios text;
BEGIN
    IF p_usuario IS DISTINCT FROM seguridad.usuario_actual() OR seguridad.rol_actual() NOT IN ('CIU', 'MOR') THEN
        RAISE EXCEPTION 'solo el dueño elimina su cuenta' USING ERRCODE = 'P0020';
    END IF;
    SELECT * INTO v FROM seguridad.usuario WHERE usuario_id = p_usuario FOR UPDATE;
    IF v.estado = 'baja' THEN
        RETURN 'La cuenta ya está dada de baja';
    END IF;
    -- Un trámite abierto puede tener un pago en curso (también el predial): primero se termina o se cancela.
    SELECT string_agg(folio, ', ' ORDER BY folio) INTO v_folios
      FROM tramites.tramite
     WHERE solicitante_id = p_usuario AND estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado');
    IF v_folios IS NOT NULL THEN
        RETURN 'Tienes trámites abiertos (' || v_folios || '). Espera a que terminen o cancélalos antes de eliminar tu cuenta.';
    END IF;
    UPDATE seguridad.usuario
       SET estado = 'baja', eliminada_en = now(),
           correo = 'eliminada-' || usuario_id || '@cuentas.invalid',
           password_hash = '!', totp_secreto_cifrado = NULL, totp_ultimo_paso = NULL,
           intentos_fallidos = 0, bloqueado_hasta = NULL, bloqueada_antes_de_baja = false
     WHERE usuario_id = p_usuario;
    -- Los enlaces que quedaran (restablecer la contraseña, verificar el correo) ya no sirven.
    UPDATE seguridad.token_un_uso SET anulado_en = now()
     WHERE usuario_id = p_usuario AND usado_en IS NULL AND anulado_en IS NULL;
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION seguridad.eliminar_cuenta(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION seguridad.eliminar_cuenta(bigint) TO catastro_app;

-- La cuenta eliminada ya no aparta la identidad: la nueva que la prueba se une a la misma persona (antes, #619).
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
        ELSIF EXISTS (SELECT 1 FROM seguridad.usuario WHERE persona_id = v_destino AND eliminada_en IS NULL) THEN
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

-- Administración → Usuarios distingue la cuenta que eliminó su dueño de la que dio de baja el Administrador.
CREATE OR REPLACE VIEW seguridad.v_usuario_admin AS
SELECT u.usuario_id,
       coalesce(p.razon_social, concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno)) AS nombre,
       u.correo::text AS correo,
       r.clave::text AS rol,
       r.nombre AS rol_nombre,
       CASE WHEN u.estado = 'baja' THEN 'baja'
            WHEN u.estado = 'bloqueada' OR u.bloqueado_hasta > now() THEN 'bloqueado'
            WHEN u.estado = 'pendiente' THEN 'sin_verificar'
            ELSE 'activo' END AS estado,
       u.totp_secreto_cifrado IS NOT NULL AS tiene_totp,
       (SELECT max(s.ultimo_uso) FROM seguridad.sesion s WHERE s.usuario_id = u.usuario_id) AS ultimo_acceso,
       u.creado_en,
       u.correo_verificado_en IS NOT NULL AS correo_verificado,
       u.celular_verificado_en IS NOT NULL AS celular_verificado,
       u.intentos_fallidos,
       u.bloqueado_hasta,
       EXISTS (SELECT 1 FROM seguridad.efirma_personal e WHERE e.usuario_id = u.usuario_id) AS tiene_efirma,
       u.eliminada_en
  FROM seguridad.usuario u
  JOIN seguridad.rol r USING (rol_id)
  JOIN padron.persona p USING (persona_id);
