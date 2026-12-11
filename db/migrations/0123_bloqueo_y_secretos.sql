-- #631: una cuenta bloqueada que se da de baja vuelve bloqueada al reactivarla.
ALTER TABLE seguridad.usuario ADD COLUMN bloqueada_antes_de_baja boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN seguridad.usuario.bloqueada_antes_de_baja IS 'La cuenta estaba bloqueada cuando se dio de baja (#631)';

-- Las que hoy están de baja: su estado anterior quedó en la bitácora.
UPDATE seguridad.usuario u SET bloqueada_antes_de_baja = true
 WHERE u.estado = 'baja'
   AND 'bloqueada' = (SELECT b.valor_anterior ->> 'estado' FROM auditoria.bitacora b
                       WHERE b.entidad = 'seguridad.usuario' AND b.entidad_id = u.usuario_id::text
                         AND b.valor_nuevo ->> 'estado' = 'baja' AND b.valor_anterior ->> 'estado' <> 'baja'
                       ORDER BY b.bitacora_id DESC LIMIT 1);

-- #631: el hash de la contraseña y el secreto del segundo factor ya no llegan a la bitácora (que no se borra). Si
-- cambiaron, el valor nuevo lo dice, para que el cambio siga saliendo en el resumen.
CREATE FUNCTION auditoria.fn_sin_secretos(p_fila jsonb, p_antes jsonb DEFAULT NULL) RETURNS jsonb
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog AS $$
    SELECT p_fila || coalesce((
        SELECT jsonb_object_agg(k, CASE WHEN p_antes IS NULL OR p_antes -> k = p_fila -> k THEN '[protegido]' ELSE '[protegido: cambió]' END)
          FROM unnest(ARRAY['password_hash', 'totp_secreto_cifrado']) AS k
         WHERE p_fila ->> k IS NOT NULL), '{}')
$$;
REVOKE EXECUTE ON FUNCTION auditoria.fn_sin_secretos(jsonb, jsonb) FROM PUBLIC;

CREATE OR REPLACE FUNCTION auditoria.fn_auditar() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
BEGIN
    INSERT INTO auditoria.bitacora (usuario_id, request_id, accion, entidad, entidad_id, valor_anterior, valor_nuevo, hash)
    VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
            nullif(current_setting('app.request_id', true), '')::uuid,
            TG_OP, TG_TABLE_SCHEMA || '.' || TG_TABLE_NAME,
            coalesce(to_jsonb(NEW), to_jsonb(OLD)) ->> TG_ARGV[0],
            CASE WHEN TG_OP <> 'INSERT' THEN auditoria.fn_sin_secretos(to_jsonb(OLD) - 'geom') END,
            CASE WHEN TG_OP <> 'DELETE' THEN auditoria.fn_sin_secretos(to_jsonb(NEW) - 'geom', to_jsonb(OLD)) END,
            '\x00'::bytea);
    RETURN coalesce(NEW, OLD);
END $$;
