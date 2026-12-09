-- RF-EDI-03: la manzana cubre el trazo completo. Desde el trigger inicial se aceptaba hasta 0.5 m
-- fuera de la manzana; ahora solo 1 cm, que es la precisión de las coordenadas (7 decimales de grado
-- ≈ 1.1 cm) y absorbe el ruido de punto flotante de los lotes sintéticos (ninguno sale ni 0.1 mm).
-- El mismo margen vale al validar el trazo, al guardar el predio (trigger) y en la clave (Ordenes.cs).

CREATE OR REPLACE FUNCTION cartografia.validar_trazo(g geometry, p_excluir bigint[])
 RETURNS TABLE(area_m2 numeric, dentro_municipio boolean, manzana_id bigint, manzana text, traslape text)
 LANGUAGE sql
 STABLE
AS $function$
    SELECT round(ST_Area(ST_Transform(g, 32615))::numeric, 2),
           EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_CoveredBy(g, m.geom)),
           z.manzana_id, z.numero::text,
           (SELECT coalesce(p.clave_catastral::text, 'en trámite ' || p.predio_id)
              FROM cartografia.predios_en_caja(g) c (predio_id)
             CROSS JOIN LATERAL (SELECT * FROM cartografia.predio q WHERE q.predio_id = c.predio_id OFFSET 0) p
             WHERE p.predio_id <> ALL (p_excluir) AND p.estado <> 'baja' AND p.nivel = '00'
               AND p.geom && g AND ST_Relate(p.geom, g, '2********')
             LIMIT 1)
      FROM (SELECT 1) uno
      LEFT JOIN LATERAL (SELECT z.manzana_id, z.numero FROM cartografia.manzana z
                          WHERE z.geom && g AND ST_CoveredBy(g, ST_Buffer(z.geom::geography, 0.01)::geometry)
                          LIMIT 1) z ON true
$function$;

CREATE OR REPLACE FUNCTION cartografia.fn_predio_geom()
 RETURNS trigger
 LANGUAGE plpgsql
AS $function$
DECLARE
    v_choca bigint;
BEGIN
    IF NEW.geom IS NULL THEN
        RETURN NEW;
    END IF;
    NEW.superficie_calc_m2 := round(ST_Area(ST_Transform(NEW.geom, 32615))::numeric, 2);

    IF NOT EXISTS (SELECT 1 FROM cartografia.municipio m
                   WHERE m.municipio_id = NEW.municipio AND ST_CoveredBy(NEW.geom, m.geom)) THEN
        RAISE EXCEPTION 'El predio queda fuera del límite municipal' USING ERRCODE = 'P0001';
    END IF;

    IF NEW.manzana_id IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM cartografia.manzana z
        WHERE z.manzana_id = NEW.manzana_id AND ST_CoveredBy(NEW.geom, ST_Buffer(z.geom::geography, 0.01)::geometry)) THEN
        RAISE EXCEPTION 'El predio no cae dentro de su manzana' USING ERRCODE = 'P0002';
    END IF;

    SELECT p.predio_id INTO v_choca
    FROM cartografia.predios_en_caja(NEW.geom) c (predio_id)
    CROSS JOIN LATERAL (SELECT * FROM cartografia.predio q WHERE q.predio_id = c.predio_id OFFSET 0) p
    WHERE p.predio_id <> NEW.predio_id
      AND p.estado <> 'baja'
      AND p.nivel = '00'                       -- los departamentos de condominio comparten suelo
      AND p.geom && NEW.geom
      AND ST_Relate(p.geom, NEW.geom, '2********')
    LIMIT 1;
    IF v_choca IS NOT NULL AND NEW.nivel = '00' THEN
        RAISE EXCEPTION 'Traslape con el predio %', v_choca USING ERRCODE = 'P0003';
    END IF;

    NEW.actualizado_en := now();
    RETURN NEW;
END;
$function$;
