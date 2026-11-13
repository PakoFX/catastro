-- RF-ADM-02: verificación de la cadena de hashes de la bitácora.
-- El hash usa fecha_hora::text, que depende de la zona de la sesión: se fija en UTC
-- para que insertar y verificar escriban la fecha igual.
ALTER FUNCTION auditoria.fn_bitacora_hash() SET TimeZone = 'UTC';

-- Dos pruebas por fila:
--   1. su hash sale de su hash_anterior + su contenido   -> nadie editó la fila;
--   2. su hash_anterior es el hash de otra fila          -> nadie borró la anterior.
-- No se exige que el anterior sea el id previo: con inserciones concurrentes el trigger
-- enlaza con el id más alto visible, que no siempre es el inmediato anterior.
-- ponytail: recorre la tabla completa (O(n)); con millones de filas, verificar por tramos con sello.
CREATE FUNCTION auditoria.verificar_bitacora(OUT total bigint, OUT rotos bigint, OUT primer_roto bigint)
LANGUAGE sql STABLE SET TimeZone = 'UTC' AS $$
    SELECT count(*),
           count(*) FILTER (WHERE roto),
           min(bitacora_id) FILTER (WHERE roto)
      FROM (SELECT b.bitacora_id,
                   b.hash <> digest(coalesce(b.hash_anterior, ''::bytea) ||
                                    convert_to(concat_ws('|', b.usuario_id, b.accion, b.entidad, b.entidad_id,
                                                         b.valor_anterior::text, b.valor_nuevo::text, b.fecha_hora::text), 'UTF8'),
                                    'sha256')
                   OR (b.hash_anterior IS NOT NULL
                       AND NOT EXISTS (SELECT 1 FROM auditoria.bitacora a WHERE a.hash = b.hash_anterior)) AS roto
              FROM auditoria.bitacora b) b
$$;

GRANT EXECUTE ON FUNCTION auditoria.verificar_bitacora() TO catastro_app;
