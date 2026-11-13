-- RF-ADM-01: el administrador ajusta los permisos de cada rol desde el backoffice.
-- El trigger adm_sin_tramites (0006) sigue cuidando la separación de funciones y
-- aud_rol_permiso (0001) deja cada alta y baja en la bitácora.
GRANT DELETE ON seguridad.rol_permiso TO catastro_app;
