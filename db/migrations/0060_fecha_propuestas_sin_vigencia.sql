-- RF-VAL-01: zona, servicio y manzana se aplican al aprobarse, así que su fecha es la de la aprobación,
-- no la de la propuesta. Suelo y construcción conservan la vigencia que eligió el Gestor (#268).
-- La función conserva sus permisos (CREATE OR REPLACE).

CREATE OR REPLACE FUNCTION catalogo.decidir_propuesta(p_id bigint, p_estado text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v catalogo.propuesta_valor;
    d jsonb;
    v_motivo text;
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
            v_motivo := cartografia.motivo_no_manzana((d ->> 'region_id')::bigint, d ->> 'numero', ST_SetSRID(ST_GeomFromGeoJSON(d ->> 'geojson'), 4326));
            IF v_motivo IS NOT NULL THEN
                RETURN v_motivo;
            END IF;
            INSERT INTO cartografia.manzana (region_id, numero, geom)
            VALUES ((d ->> 'region_id')::bigint, d ->> 'numero', ST_Multi(ST_SetSRID(ST_GeomFromGeoJSON(d ->> 'geojson'), 4326)));
        END IF;
    END IF;
    UPDATE catalogo.propuesta_valor
       SET estado = p_estado, desde = v.desde, decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = p_motivo
     WHERE propuesta_id = p_id;
    RETURN NULL;
END $$;
