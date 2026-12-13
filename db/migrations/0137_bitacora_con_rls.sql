-- #769: auditoria.bitacora no tenía RLS; solo la protegían los filtros de la API. Ahora la base exige lo mismo:
-- - leer: solo quien tiene `bitacora:leer:todos` en su rol (DIR y ADM de sistema, o un rol que lo reciba);
-- - registrar un evento de dominio: solo a nombre de quien hace la petición (o del sistema, sin usuario).
-- Los disparadores (fn_auditar, fn_auditar_trabajo, fn_bitacora_hash) son SECURITY DEFINER del dueño de la tabla
-- y no pasan por la RLS: la cadena de hashes sigue completa. UPDATE y DELETE siguen prohibidos (bitacora_append_only).

-- Si el usuario de la petición tiene `bitacora:leer:todos`, leído sin pasar por la RLS de seguridad.*: el mismo dato que revisa la API.
CREATE FUNCTION auditoria.fn_lee_bitacora() RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1
                     FROM seguridad.usuario u
                     JOIN seguridad.rol_permiso rp ON rp.rol_id = u.rol_id
                    WHERE u.usuario_id = nullif(current_setting('app.usuario_id', true), '')::bigint
                      AND rp.permiso = 'bitacora:leer:todos')
$$;
REVOKE ALL ON FUNCTION auditoria.fn_lee_bitacora() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION auditoria.fn_lee_bitacora() TO catastro_app;

ALTER TABLE auditoria.bitacora ENABLE ROW LEVEL SECURITY;

-- `(SELECT …)`: se evalúa una vez por consulta, no por fila.
CREATE POLICY bitacora_leer ON auditoria.bitacora FOR SELECT
    USING ((SELECT auditoria.fn_lee_bitacora()));

CREATE POLICY bitacora_registrar ON auditoria.bitacora FOR INSERT
    WITH CHECK (usuario_id IS NOT DISTINCT FROM seguridad.usuario_actual());
