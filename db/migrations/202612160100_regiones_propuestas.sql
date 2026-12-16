-- RF-VAL-01: la región y su manzana se autorizan juntas.
CREATE FUNCTION cartografia.motivo_no_region(p_region bigint, g geometry) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE
        WHEN NOT ST_IsValid(g) THEN 'El polígono se cruza consigo mismo'
        WHEN NOT EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_Covers(m.geom, g))
            THEN 'La manzana sale del municipio'
        WHEN EXISTS (SELECT 1 FROM cartografia.region r
                      WHERE r.region_id IS DISTINCT FROM p_region AND r.geom && g AND ST_Relate(g, r.geom, '2********'))
            THEN 'La manzana se encima con otra región'
        WHEN EXISTS (SELECT 1 FROM cartografia.manzana z WHERE z.geom && g AND ST_Relate(g, z.geom, '2********'))
            THEN 'Se encima con otra manzana'
        WHEN p_region IS NOT NULL AND EXISTS (
            SELECT 1 FROM cartografia.region r
             WHERE r.region_id = p_region AND ST_Distance(g::geography, r.geom::geography) > 1000)
            THEN 'La manzana queda a más de 1 km de la región; propón una región nueva'
    END
$$;
REVOKE ALL ON FUNCTION cartografia.motivo_no_region(bigint, geometry) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cartografia.motivo_no_region(bigint, geometry) TO catastro_app;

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
                        WHERE t.colonia_id = (d ->> 'colonia_id')::bigint AND lower(s.vigencia) >= v.desde) THEN
                RETURN 'Ya hay un valor que empieza en esa fecha o después';
            END IF;
            UPDATE cartografia.valor_suelo s SET vigencia = daterange(lower(s.vigencia), v.desde)
              FROM cartografia.tramo_calle t
             WHERE t.tramo_id = s.tramo_id AND t.colonia_id = (d ->> 'colonia_id')::bigint AND s.vigencia @> v.desde;
            INSERT INTO cartografia.valor_suelo (tramo_id, valor_m2, vigencia, autorizado)
            SELECT tramo_id, (d ->> 'valor_m2')::numeric, daterange(v.desde, NULL), true
              FROM cartografia.tramo_calle WHERE colonia_id = (d ->> 'colonia_id')::bigint;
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
