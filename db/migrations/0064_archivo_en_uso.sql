-- RF-MOR-01 (CES-11): una carga que falla no deja el archivo huérfano. Antes de subir se encola
-- `limpiar_archivo`; el worker borra el objeto si ninguna fila lo usa. El worker no tiene usuario en
-- RLS, así que la pregunta «¿alguien usa esta llave?» va en una función SECURITY DEFINER que solo
-- responde sí o no.
CREATE FUNCTION seguridad.archivo_en_uso(p_llave text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT EXISTS (SELECT 1 FROM seguridad.documento_identidad WHERE storage_key = p_llave)
        OR EXISTS (SELECT 1 FROM tramites.documento WHERE storage_key = p_llave)
$$;
REVOKE EXECUTE ON FUNCTION seguridad.archivo_en_uso(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION seguridad.archivo_en_uso(text) TO catastro_app;
