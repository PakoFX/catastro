-- MIG-6 (#238, RF-ADM-02): la cadena de la bitácora deja de tener ramas, y el verificador las marca como rotas.
--
-- Por qué había ramas sin que nadie manipulara nada: el disparador enlazaba cada fila con la de id más alto visible,
-- pero el id se asigna antes de tomar el candado. Con transacciones concurrentes, la fila 136 se confirmaba primero y
-- después la 134 y la 135 enlazaban las dos con la 136. El verificador (0013, 0032) lo aceptaba a propósito, y por eso
-- tampoco veía una rama insertada a mano.
--
-- 1. `auditoria.bitacora_cabeza` guarda el hash de la última fila insertada. El disparador la lee y la mueve bajo el
--    mismo candado: cada fila sigue a la anterior en orden de inserción, sin importar su id.
-- 2. El verificador marca rota toda fila que no es el primer sucesor de su hash anterior. Solo desde esta migración
--    (`desde`): las filas viejas se encadenaron con la regla anterior y sus ramas son legítimas.

LOCK TABLE auditoria.bitacora IN SHARE ROW EXCLUSIVE MODE;

CREATE TABLE auditoria.bitacora_cabeza (
    unica boolean PRIMARY KEY DEFAULT true CHECK (unica),
    hash  bytea,
    desde bigint NOT NULL          -- las filas con id mayor ya se encadenan en orden de inserción
);
INSERT INTO auditoria.bitacora_cabeza (hash, desde)
SELECT (SELECT hash FROM auditoria.bitacora ORDER BY bitacora_id DESC LIMIT 1),
       coalesce((SELECT max(bitacora_id) FROM auditoria.bitacora), 0);
REVOKE ALL ON auditoria.bitacora_cabeza FROM PUBLIC;
GRANT SELECT ON auditoria.bitacora_cabeza TO catastro_app;   -- la lee el verificador; solo el disparador la mueve

CREATE OR REPLACE FUNCTION auditoria.fn_bitacora_hash() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET TimeZone = 'UTC' SET search_path = pg_catalog, public AS $$
DECLARE
    v_prev bytea;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('auditoria.bitacora'));   -- serializa la cadena
    SELECT hash INTO v_prev FROM auditoria.bitacora_cabeza FOR UPDATE;
    NEW.hash_anterior := v_prev;
    NEW.hash := digest(coalesce(v_prev, ''::bytea) ||
                       convert_to(concat_ws('|', NEW.usuario_id, NEW.accion, NEW.entidad, NEW.entidad_id,
                                            NEW.valor_anterior::text, NEW.valor_nuevo::text, NEW.fecha_hora::text), 'UTF8'),
                       'sha256');
    UPDATE auditoria.bitacora_cabeza SET hash = NEW.hash;
    RETURN NEW;
END $$;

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
                   OR (b.hash_anterior IS NOT NULL AND a.hash IS NULL)
                   OR (b.nueva AND row_number() OVER (PARTITION BY b.nueva, b.hash_anterior ORDER BY b.bitacora_id) > 1) AS roto
              FROM (SELECT x.*, x.bitacora_id > c.desde AS nueva
                      FROM auditoria.bitacora x CROSS JOIN auditoria.bitacora_cabeza c) b
              LEFT JOIN (SELECT DISTINCT hash FROM auditoria.bitacora) a ON a.hash = b.hash_anterior) b
$$;
