-- Baja de predio (RF-MOV-05): sin trazo; la OT llega directo al Director.

-- 1) Requisitos: identidad del titular y escritura.
-- ponytail: la escritura como justificante; si Catastro pide un dictamen (vía pública, demolición) va aquí.
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio)
SELECT 'baja'::catalogo.tipo_tramite, d.tipo_documento_id, d.aplica_a::text::catalogo.tipo_persona, true
  FROM catalogo.tipo_documento d WHERE d.clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER')
UNION ALL
SELECT 'baja', d.tipo_documento_id, NULL, true FROM catalogo.tipo_documento d WHERE d.clave = 'ESCRITURA';

-- 2) La baja: un predio activo y sin adeudo; no hace falta que esté trazado.
CREATE OR REPLACE FUNCTION cartografia.motivo_no_movimiento(p_tipo text, p_predios bigint[])
RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE
        WHEN p_tipo = 'fusion' AND count(*) < 2 THEN 'Elige al menos dos predios para fusionar'
        WHEN p_tipo = 'subdivision' AND count(*) <> 1 THEN 'Se subdivide un predio a la vez'
        WHEN p_tipo = 'baja' AND count(*) <> 1 THEN 'Se da de baja un predio a la vez'
        WHEN count(*) <> cardinality(p_predios) OR bool_or(p.estado <> 'activo')
            THEN 'Todos los predios deben estar activos'
        WHEN p_tipo <> 'baja' AND bool_or(p.geom IS NULL) THEN 'Todos los predios deben estar trazados'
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
