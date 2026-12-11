-- #679: subir otra vez un documento de identidad reemplaza el anterior. Antes cada subida dejaba otra fila y otro
-- archivo para siempre. La persona solo borra sus propias filas; el archivo viejo lo borra `limpiar_archivo`, que
-- pregunta a `seguridad.archivo_en_uso` y ya no lo encuentra.
GRANT DELETE ON seguridad.documento_identidad TO catastro_app;
CREATE POLICY documento_identidad_reemplazo ON seguridad.documento_identidad FOR DELETE
    USING (usuario_id = seguridad.usuario_actual());
