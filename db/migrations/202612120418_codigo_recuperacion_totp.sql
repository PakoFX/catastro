-- #889 (RF-CTA-15): códigos de recuperación del segundo factor, de un solo uso, como en GitHub o Google. Con uno de
-- ellos el personal entra aunque haya perdido su app autenticadora; así el único ADM no se queda fuera de la app.
-- Solo se guarda la huella de cada código (HMAC-SHA-256 con una llave derivada de TOTP_LLAVE), nunca el código.
CREATE TABLE seguridad.codigo_recuperacion (
    codigo_recuperacion_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id             bigint      NOT NULL REFERENCES seguridad.usuario (usuario_id),
    codigo_hash            bytea       NOT NULL CHECK (length(codigo_hash) = 32),
    usado_en               timestamptz,
    creado_en              timestamptz NOT NULL DEFAULT now(),
    UNIQUE (usuario_id, codigo_hash)
);
COMMENT ON TABLE seguridad.codigo_recuperacion IS
    'Códigos de recuperación del segundo factor (RF-CTA-15, #889): huella HMAC de cada uno; usado_en marca el que ya sirvió';

-- Cada quien ve y usa los suyos. El ADM los borra al reiniciar el TOTP de otra cuenta (RF-CTA-08); un DELETE con
-- WHERE también pasa por las políticas de SELECT, así que el ADM necesita las dos. Ni él ve un código: solo huellas.
ALTER TABLE seguridad.codigo_recuperacion ENABLE ROW LEVEL SECURITY;
CREATE POLICY codigo_recuperacion_propio ON seguridad.codigo_recuperacion
    USING (usuario_id = seguridad.usuario_actual())
    WITH CHECK (usuario_id = seguridad.usuario_actual());
CREATE POLICY codigo_recuperacion_adm_ver ON seguridad.codigo_recuperacion FOR SELECT
    USING (seguridad.rol_actual() = 'ADM');
CREATE POLICY codigo_recuperacion_adm_borrar ON seguridad.codigo_recuperacion FOR DELETE
    USING (seguridad.rol_actual() = 'ADM');
GRANT SELECT, INSERT, UPDATE, DELETE ON seguridad.codigo_recuperacion TO catastro_app;

CREATE TRIGGER aud_codigo_recuperacion AFTER INSERT OR UPDATE OR DELETE ON seguridad.codigo_recuperacion
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('codigo_recuperacion_id');

-- Como en la 0123: la huella tampoco llega a la bitácora, que no se borra.
CREATE OR REPLACE FUNCTION auditoria.fn_sin_secretos(p_fila jsonb, p_antes jsonb DEFAULT NULL) RETURNS jsonb
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog AS $$
    SELECT p_fila || coalesce((
        SELECT jsonb_object_agg(k, CASE WHEN p_antes IS NULL OR p_antes -> k = p_fila -> k THEN '[protegido]' ELSE '[protegido: cambió]' END)
          FROM unnest(ARRAY['password_hash', 'totp_secreto_cifrado', 'codigo_hash']) AS k
         WHERE p_fila ->> k IS NOT NULL), '{}')
$$;
