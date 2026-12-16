-- RF-VAL-01: permite proponer valor de suelo para una sola calle dentro de una colonia (datos ? 'calle_id').
-- Sin 'calle_id' en datos, el comportamiento por colonia completa queda igual.
-- También expone calle_id y colonia_id en v_tramo_valor_servicios para la capa valores_calle de Martin.

CREATE OR REPLACE VIEW cartografia.v_tramo_valor_servicios AS
SELECT t.tramo_id,
       c.nombre,
       col.nombre AS colonia,
       (SELECT v.valor_m2::float8
          FROM cartografia.valor_suelo v
         WHERE v.tramo_id = t.tramo_id AND v.autorizado AND v.vigencia @> catalogo.hoy()
         LIMIT 1) AS valor_m2,
       (SELECT count(*)::int
          FROM cartografia.mv_servicio_tramo_actual s
         WHERE s.tramo_id = t.tramo_id AND s.disponible
           AND s.servicio IN ('agua_potable', 'drenaje_sanitario', 'energia_electrica', 'pavimento')) AS basicos,
       (SELECT string_agg(s.servicio::text, ',' ORDER BY s.servicio::text)
          FROM cartografia.mv_servicio_tramo_actual s
         WHERE s.tramo_id = t.tramo_id AND s.disponible) AS servicios,
       t.geom,
       t.calle_id,
       t.colonia_id
  FROM cartografia.tramo_calle t
  JOIN cartografia.calle c USING (calle_id)
  LEFT JOIN cartografia.colonia col USING (colonia_id);

GRANT SELECT ON cartografia.v_tramo_valor_servicios TO catastro_martin;

CREATE OR REPLACE FUNCTION catalogo.decidir_propuesta(p_id bigint, p_estado text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v catalogo.propuesta_valor;
    d jsonb;
    v_motivo text;
    g geometry;
    v_region bigint;
    v_zona text;
    v_numero text;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT * INTO v FROM catalogo.propuesta_valor WHERE propuesta_id = p_id FOR UPDATE;
    IF v.propuesta_id IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF v.estado <> 'por_autorizar' THEN
        RETURN 'Esa propuesta ya se decidió';
    ELSIF v.propuesta_por = seguridad.usuario_actual() THEN
        RETURN 'No puedes decidir lo que tú propusiste';
    END IF;
    d := v.datos;
    IF p_estado = 'aprobada' THEN
        IF v.tipo IN ('manzana', 'zona') THEN
            LOCK TABLE cartografia.manzana IN SHARE ROW EXCLUSIVE MODE;
        END IF;
        -- Zona, servicio y manzana no tienen vigencia: valen desde el día en que se aprueban (RF-VAL-01).
        IF v.tipo IN ('zona', 'servicio', 'manzana') THEN
            v.desde := (now() AT TIME ZONE 'America/Mexico_City')::date;
        END IF;
        IF v.tipo = 'suelo' THEN
            IF EXISTS (SELECT 1 FROM cartografia.valor_suelo s JOIN cartografia.tramo_calle t USING (tramo_id)
                        WHERE t.colonia_id = (d ->> 'colonia_id')::bigint
                          AND (NOT (d ? 'calle_id') OR t.calle_id = (d ->> 'calle_id')::bigint)
                          AND lower(s.vigencia) >= v.desde) THEN
                RETURN 'Ya hay un valor que empieza en esa fecha o después';
            END IF;
            UPDATE cartografia.valor_suelo s SET vigencia = daterange(lower(s.vigencia), v.desde)
              FROM cartografia.tramo_calle t
             WHERE t.tramo_id = s.tramo_id
               AND t.colonia_id = (d ->> 'colonia_id')::bigint
               AND (NOT (d ? 'calle_id') OR t.calle_id = (d ->> 'calle_id')::bigint)
               AND s.vigencia @> v.desde;
            INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
            SELECT tramo_id, (d ->> 'valor_m2')::numeric, daterange(v.desde, NULL), true
              FROM cartografia.tramo_calle
             WHERE colonia_id = (d ->> 'colonia_id')::bigint
               AND (NOT (d ? 'calle_id') OR calle_id = (d ->> 'calle_id')::bigint);
        ELSIF v.tipo = 'construccion' THEN
            IF EXISTS (SELECT 1 FROM catalogo.valor_construccion WHERE tipologia_id = (d ->> 'tipologia_id')::smallint AND lower(vigencia) >= v.desde) THEN
                RETURN 'Ya hay un valor que empieza en esa fecha o después';
            END IF;
            UPDATE catalogo.valor_construccion SET vigencia = daterange(lower(vigencia), v.desde)
             WHERE tipologia_id = (d ->> 'tipologia_id')::smallint AND vigencia @> v.desde;
            INSERT INTO catalogo.valor_construccion (tipologia_id, valor_m2, vigencia)
            VALUES ((d ->> 'tipologia_id')::smallint, (d ->> 'valor_m2')::numeric, daterange(v.desde, NULL));
        ELSIF v.tipo = 'zona' THEN
            UPDATE cartografia.region SET tipo_zona = (d ->> 'tipo_zona')::catalogo.tipo_zona WHERE region_id = (d ->> 'region_id')::bigint;
        ELSIF v.tipo = 'servicio' THEN
            INSERT INTO cartografia.servicio_tramo (tramo_id, servicio, disponible, fecha)
            SELECT tramo_id, (d ->> 'servicio')::catalogo.servicio, (d ->> 'disponible')::boolean, v.desde
              FROM cartografia.tramo_calle WHERE colonia_id = (d ->> 'colonia_id')::bigint
            ON CONFLICT (tramo_id, servicio, fecha) DO UPDATE SET disponible = excluded.disponible;
        ELSE
            g := ST_SetSRID(ST_GeomFromGeoJSON(d ->> 'geojson'), 4326);
            v_region := (d ->> 'region_id')::bigint;
            IF d ? 'region_nueva' THEN
                LOCK TABLE cartografia.region IN SHARE ROW EXCLUSIVE MODE;
                v_motivo := cartografia.motivo_no_region(NULL, g);
                IF v_motivo IS NOT NULL THEN
                    RETURN v_motivo;
                END IF;
                v_zona := d -> 'region_nueva' ->> 'zona';
                SELECT lpad(n::text, 2, '0') INTO v_numero
                  FROM generate_series(1, 99) n
                 WHERE NOT EXISTS (SELECT 1 FROM cartografia.region r
                                    WHERE r.zona = v_zona AND r.numero = lpad(n::text, 2, '0'))
                 ORDER BY n LIMIT 1;
                IF v_numero IS NULL THEN
                    RETURN 'La zona ya no tiene números de región libres';
                END IF;
                INSERT INTO cartografia.region (zona, numero, nombre, tipo_zona, geom)
                VALUES (v_zona, v_numero, d -> 'region_nueva' ->> 'nombre',
                        (d -> 'region_nueva' ->> 'tipo_zona')::catalogo.tipo_zona, ST_Multi(g))
                RETURNING region_id INTO v_region;
                d := d || jsonb_build_object('region_id', v_region, 'region_creada', v_zona || '-' || v_numero);
            ELSIF (d ->> 'ampliar')::boolean IS TRUE THEN
                v_motivo := cartografia.motivo_no_region(v_region, g);
                IF v_motivo IS NOT NULL THEN
                    RETURN v_motivo;
                END IF;
                SELECT d || jsonb_build_object('region_anterior', ST_AsGeoJSON(geom)) INTO d
                  FROM cartografia.region WHERE region_id = v_region;
                UPDATE cartografia.region SET geom = ST_Multi(ST_Union(geom, g)) WHERE region_id = v_region;
            END IF;
            v_motivo := cartografia.motivo_no_manzana(v_region, d ->> 'numero', g);
            IF v_motivo IS NOT NULL THEN
                RETURN v_motivo;
            END IF;
            INSERT INTO cartografia.manzana (region_id, numero, geom)
            VALUES (v_region, d ->> 'numero', ST_Multi(g));
        END IF;
    END IF;
    UPDATE catalogo.propuesta_valor
       SET estado = p_estado, datos = d, desde = v.desde, decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = p_motivo
     WHERE propuesta_id = p_id;
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION catalogo.impacto_propuesta(p_tipo text, p_datos jsonb) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE p_tipo
        WHEN 'suelo' THEN (SELECT count(p.predio_id)::int FROM cartografia.tramo_calle t
                             JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
                              AND (NOT (p_datos ? 'calle_id') OR t.calle_id = (p_datos ->> 'calle_id')::bigint))
        WHEN 'servicio' THEN (SELECT count(p.predio_id)::int FROM cartografia.tramo_calle t
                             JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
                              AND coalesce((SELECT s.disponible FROM cartografia.servicio_tramo s
                                             WHERE s.tramo_id = t.tramo_id AND s.servicio = (p_datos ->> 'servicio')::catalogo.servicio
                                             ORDER BY s.fecha DESC LIMIT 1), false)
                                  IS DISTINCT FROM coalesce((p_datos ->> 'disponible')::boolean, true))
        WHEN 'construccion' THEN (SELECT count(DISTINCT x.predio_id)::int FROM catalogo.tipologia_construccion tc
                             LEFT JOIN cartografia.construccion x ON x.tipologia_id = tc.tipologia_id AND x.vigente
                            WHERE tc.tipologia_id = (p_datos ->> 'tipologia_id')::smallint GROUP BY tc.tipologia_id)
        WHEN 'zona' THEN (SELECT count(p.predio_id)::int FROM cartografia.region r
                             LEFT JOIN cartografia.manzana z USING (region_id)
                             LEFT JOIN cartografia.predio p ON p.manzana_id = z.manzana_id AND p.estado <> 'baja'
                            WHERE r.region_id = (p_datos ->> 'region_id')::bigint GROUP BY r.region_id)
        WHEN 'manzana' THEN (SELECT 0 FROM cartografia.region WHERE region_id = (p_datos ->> 'region_id')::bigint)
    END
$$;

CREATE OR REPLACE FUNCTION catalogo.valor_actual_propuesta(p_tipo text, p_datos jsonb) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE p_tipo
        WHEN 'suelo' THEN (
            SELECT CASE WHEN min(v.valor_m2) = max(v.valor_m2) THEN '$' || to_char(min(v.valor_m2), 'FM999,999,990.00') || ' por m²'
                        ELSE 'de ' || '$' || to_char(min(v.valor_m2), 'FM999,999,990.00') || ' a ' || '$' || to_char(max(v.valor_m2), 'FM999,999,990.00') || ' por m²' END
              FROM cartografia.tramo_calle t JOIN cartografia.valor_suelo v USING (tramo_id)
             WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
               AND (NOT (p_datos ? 'calle_id') OR t.calle_id = (p_datos ->> 'calle_id')::bigint)
               AND v.vigencia @> catalogo.hoy()
            HAVING count(*) > 0)
        WHEN 'construccion' THEN (
            SELECT '$' || to_char(v.valor_m2, 'FM999,999,990.00') || ' por m²' FROM catalogo.valor_construccion v
             WHERE v.tipologia_id = (p_datos ->> 'tipologia_id')::smallint AND v.vigencia @> catalogo.hoy())
        WHEN 'zona' THEN (SELECT 'zona ' || r.tipo_zona::text FROM cartografia.region r WHERE r.region_id = (p_datos ->> 'region_id')::bigint)
        WHEN 'servicio' THEN (
            SELECT format('%s de %s tramos con el servicio', count(*) FILTER (WHERE x.disponible), count(*))
              FROM cartografia.tramo_calle t
              LEFT JOIN LATERAL (SELECT s.disponible FROM cartografia.servicio_tramo s
                                  WHERE s.tramo_id = t.tramo_id AND s.servicio = (p_datos ->> 'servicio')::catalogo.servicio
                                  ORDER BY s.fecha DESC LIMIT 1) x ON true
             WHERE t.colonia_id = (p_datos ->> 'colonia_id')::bigint
            HAVING count(*) > 0)
    END
$$;

CREATE OR REPLACE FUNCTION catalogo.anular_propuesta(p_id bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v catalogo.propuesta_valor;
    hoy date := (now() AT TIME ZONE 'America/Mexico_City')::date;
    v_tramos bigint[];
    v_hastas date[];
    v_hasta date;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT * INTO v FROM catalogo.propuesta_valor WHERE propuesta_id = p_id FOR UPDATE;
    IF v.propuesta_id IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF v.estado <> 'aprobada' OR v.tipo NOT IN ('suelo', 'construccion') THEN
        RETURN 'Solo se anula un valor de suelo o de construcción aprobado';
    ELSIF v.desde <= hoy THEN
        RETURN 'Ese valor ya está vigente: propón uno nuevo';
    END IF;

    IF v.tipo = 'suelo' THEN
        -- Dos pasos: primero se borra el valor futuro y después el anterior se alarga hasta donde llegaba
        -- (la restricción de exclusión no deja encimarlos en una sola sentencia).
        SELECT coalesce(array_agg(s.tramo_id), '{}'), coalesce(array_agg(upper(s.vigencia)), '{}')
          INTO v_tramos, v_hastas
          FROM cartografia.valor_suelo s JOIN cartografia.tramo_calle t ON t.tramo_id = s.tramo_id
         WHERE t.colonia_id = (v.datos ->> 'colonia_id')::bigint
           AND (NOT (v.datos ? 'calle_id') OR t.calle_id = (v.datos ->> 'calle_id')::bigint)
           AND lower(s.vigencia) = v.desde;
        DELETE FROM cartografia.valor_suelo WHERE tramo_id = ANY (v_tramos) AND lower(vigencia) = v.desde;
        UPDATE cartografia.valor_suelo s SET vigencia = daterange(lower(s.vigencia), x.hasta)
          FROM unnest(v_tramos, v_hastas) AS x (tramo_id, hasta)
         WHERE s.tramo_id = x.tramo_id AND upper(s.vigencia) = v.desde;
    ELSE
        DELETE FROM catalogo.valor_construccion
         WHERE tipologia_id = (v.datos ->> 'tipologia_id')::smallint AND lower(vigencia) = v.desde
        RETURNING upper(vigencia) INTO v_hasta;
        UPDATE catalogo.valor_construccion SET vigencia = daterange(lower(vigencia), v_hasta)
         WHERE tipologia_id = (v.datos ->> 'tipologia_id')::smallint AND upper(vigencia) = v.desde;
    END IF;

    UPDATE catalogo.propuesta_valor
       SET estado = 'anulada', anulada_por = seguridad.usuario_actual(), anulada_en = now(), motivo_anulacion = trim(p_motivo)
     WHERE propuesta_id = p_id;
    RETURN NULL;
END $$;
