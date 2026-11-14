-- Fusión y subdivisión (RF-MOV-03, RF-MOV-04, ERS §7.3): la OT lleva varios predios con su
-- papel y el borrador es una lista de lotes (los lotes de una subdivisión comparten lados y
-- no caben en un MultiPolygon válido).

-- 1) Papel de cada predio y borrador por lotes. El borrador de un solo polígono pasa a la lista.
ALTER TABLE tramites.ot_predio
    ADD COLUMN rol text NOT NULL DEFAULT 'resultado' CHECK (rol IN ('origen', 'resultado')),
    ADD COLUMN lotes geometry(Polygon, 4326)[] NOT NULL DEFAULT '{}';
UPDATE tramites.ot_predio SET lotes = ARRAY(SELECT (ST_Dump(geom_borrador)).geom) WHERE geom_borrador IS NOT NULL;
ALTER TABLE tramites.ot_predio DROP COLUMN geom_borrador;

-- 2) Requisitos: identidad del titular y escritura; croquis (fusión) o plano de lotificación (subdivisión).
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a)
VALUES ('PLANO_LOTIFICACION', 'Plano de lotificación autorizado por Desarrollo Urbano', 'ambas');
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio)
SELECT m.tipo, d.tipo_documento_id, d.aplica_a::text::catalogo.tipo_persona, true
  FROM catalogo.tipo_documento d
 CROSS JOIN (VALUES ('fusion'::catalogo.tipo_tramite), ('subdivision')) m(tipo)
 WHERE d.clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER')
UNION ALL
SELECT m.tipo, d.tipo_documento_id, NULL, true
  FROM catalogo.tipo_documento d
  JOIN (VALUES ('fusion'::catalogo.tipo_tramite, 'ESCRITURA'), ('fusion', 'CROQUIS'),
               ('subdivision', 'ESCRITURA'), ('subdivision', 'PLANO_LOTIFICACION')) m(tipo, clave)
    ON m.clave = d.clave;

-- 3) Validación de un trazo: los predios de la misma OT (la madre, los que se fusionan) no
--    cuentan como traslape.
DROP FUNCTION cartografia.validar_trazo(geometry, bigint);
CREATE FUNCTION cartografia.validar_trazo(g geometry, p_excluir bigint[])
RETURNS TABLE (area_m2 numeric, dentro_municipio boolean, manzana_id bigint, manzana text, traslape text)
LANGUAGE sql STABLE AS $$
    SELECT round(ST_Area(ST_Transform(g, 32615))::numeric, 2),
           EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_CoveredBy(g, m.geom)),
           z.manzana_id, z.numero::text,
           (SELECT coalesce(p.clave_catastral::text, 'en trámite ' || p.predio_id)
              FROM cartografia.predio p
             WHERE p.predio_id <> ALL (p_excluir) AND p.estado <> 'baja' AND p.nivel = '00'
               AND p.geom && g AND ST_Relate(p.geom, g, '2********')
             LIMIT 1)
      FROM (SELECT 1) uno
      LEFT JOIN LATERAL (SELECT z.manzana_id, z.numero FROM cartografia.manzana z
                          WHERE z.geom && g AND ST_CoveredBy(g, ST_Buffer(z.geom::geography, 0.5)::geometry)
                          LIMIT 1) z ON true
$$;
GRANT EXECUTE ON FUNCTION cartografia.validar_trazo(geometry, bigint[]) TO catastro_app;

-- 4) RF-MOV-03/04/05: por qué no procede (NULL = procede). Fusión: dos o más, activos, misma
--    manzana, colindantes, mismos propietarios y sin adeudo. Subdivisión: uno, activo, sin adeudo.
--    ponytail: «colindan» = su unión con 1 cm de holgura es una sola pieza; dos predios que solo
--    se tocan en una esquina pasan. Medir el lado común si eso importa.
CREATE FUNCTION cartografia.motivo_no_movimiento(p_tipo text, p_predios bigint[])
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN p_tipo = 'fusion' AND count(*) < 2 THEN 'Elige al menos dos predios para fusionar'
        WHEN p_tipo = 'subdivision' AND count(*) <> 1 THEN 'Se subdivide un predio a la vez'
        WHEN count(*) <> cardinality(p_predios) OR bool_or(p.estado <> 'activo' OR p.geom IS NULL)
            THEN 'Todos los predios deben estar activos y trazados'
        WHEN p_tipo = 'fusion' AND count(DISTINCT p.manzana_id) > 1 THEN 'Los predios deben estar en la misma manzana'
        WHEN p_tipo = 'fusion'
         AND ST_NumGeometries(ST_Union(ST_Buffer(ST_Transform(p.geom, 32615), 0.01))) > 1
            THEN 'Los predios no colindan'
        WHEN p_tipo = 'fusion' AND count(DISTINCT (
                SELECT string_agg(pp.persona_id || ':' || pp.porcentaje, ',' ORDER BY pp.persona_id)
                  FROM padron.propietario_predio pp
                 WHERE pp.predio_id = p.predio_id AND upper_inf(pp.vigencia))) > 1
            THEN 'Los predios deben tener los mismos propietarios'
        WHEN EXISTS (SELECT 1 FROM padron.historial_predial h WHERE h.predio_id = ANY (p_predios) AND h.saldo > 0)
            THEN 'Hay predial pendiente; ponte al corriente antes del movimiento'
    END
      FROM cartografia.predio p
     WHERE p.predio_id = ANY (p_predios)
$$;
GRANT EXECUTE ON FUNCTION cartografia.motivo_no_movimiento(text, bigint[]) TO catastro_app;
