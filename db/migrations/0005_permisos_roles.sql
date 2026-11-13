-- =====================================================================
-- 0005 · Permisos de los roles de BD
--
-- Los roles (LOGIN + contraseña) se crean fuera de las migraciones porque
-- son del clúster, no de la base: en local los crea
-- infra/postgres/00_roles.sh al iniciar el contenedor.
--
--   catastro_app      la API. NO es dueño de nada, así RLS sí le aplica.
--   catastro_publico  el verificador público: SOLO v_verificador_publico.
--   catastro_martin   Martin: SOLO capas públicas (sin predios).
-- =====================================================================

-- La app: lee y escribe negocio, sin DELETE (nada se borra: estados y vigencias).
GRANT USAGE ON SCHEMA catalogo, cartografia, padron, tramites, pagos, seguridad, auditoria TO catastro_app;
GRANT SELECT ON ALL TABLES IN SCHEMA catalogo TO catastro_app;
GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA cartografia, padron, tramites, pagos, seguridad TO catastro_app;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA cartografia, padron, tramites, pagos, seguridad, auditoria TO catastro_app;
GRANT SELECT, INSERT ON auditoria.bitacora, auditoria.registro_solicitud TO catastro_app;
GRANT SELECT, INSERT, UPDATE ON auditoria.cola_trabajo TO catastro_app;
-- REFRESH MATERIALIZED VIEW exige ser dueño: la función corre con los permisos del dueño.
ALTER FUNCTION auditoria.refrescar_vistas(text) SECURITY DEFINER SET search_path = pg_catalog, public;
REVOKE EXECUTE ON FUNCTION auditoria.refrescar_vistas(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION auditoria.refrescar_vistas(text) TO catastro_app;

-- Verificador público: una sola vista.
GRANT USAGE ON SCHEMA tramites TO catastro_publico;
GRANT SELECT ON tramites.v_verificador_publico TO catastro_publico;

-- Martin: capas públicas. Nunca cartografia.predio (RLS no aplica a teselas de Martin).
GRANT USAGE ON SCHEMA cartografia TO catastro_martin;
GRANT SELECT ON cartografia.region, cartografia.colonia, cartografia.manzana,
                cartografia.calle, cartografia.tramo_calle TO catastro_martin;
