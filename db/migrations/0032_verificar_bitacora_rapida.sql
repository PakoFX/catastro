-- RF-ADM-02: la verificación de la cadena deja de ser cuadrática.
-- Antes buscaba el hash anterior de cada fila recorriendo la tabla (no hay índice por hash): con
-- 184 000 filas pasaba de 5 minutos. Ahora se cruzan los dos lados una sola vez con un hash join;
-- las dos pruebas de la 0013 son las mismas y no hace falta un índice que encarezca cada inserción.
-- ponytail: sigue leyendo la tabla completa; con millones de filas, verificar por tramos con sello.
CREATE OR REPLACE FUNCTION auditoria.verificar_bitacora(OUT total bigint, OUT rotos bigint, OUT primer_roto bigint)
LANGUAGE sql STABLE SET TimeZone = 'UTC' SET enable_nestloop = off AS $$
    SELECT count(*),
           count(*) FILTER (WHERE roto),
           min(bitacora_id) FILTER (WHERE roto)
      FROM (SELECT b.bitacora_id,
                   b.hash <> digest(coalesce(b.hash_anterior, ''::bytea) ||
                                    convert_to(concat_ws('|', b.usuario_id, b.accion, b.entidad, b.entidad_id,
                                                         b.valor_anterior::text, b.valor_nuevo::text, b.fecha_hora::text), 'UTF8'),
                                    'sha256')
                   OR (b.hash_anterior IS NOT NULL AND a.hash IS NULL) AS roto
              FROM auditoria.bitacora b
              LEFT JOIN (SELECT DISTINCT hash FROM auditoria.bitacora) a ON a.hash = b.hash_anterior) b
$$;
