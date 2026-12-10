-- PAK-19: un alta rural sin manzana reserva el primer número 900–999 al autorizar.
-- Las regiones rurales sin cartografía de referencia se agrupan en 02-00.
CREATE FUNCTION cartografia.candidato_sector_rural(g geometry)
RETURNS TABLE (region_id bigint, numero text)
LANGUAGE sql STABLE SET search_path = pg_catalog, public AS $$
    WITH destino AS (
        SELECT r.region_id
          FROM cartografia.region r
         WHERE r.tipo_zona = 'rural' AND (r.zona, r.numero) <> ('02', '00')
           AND r.geom && g AND ST_CoveredBy(g, r.geom)
         ORDER BY r.zona, r.numero
         LIMIT 1
    ), region AS (
        SELECT coalesce((SELECT d.region_id FROM destino d),
                        (SELECT r.region_id FROM cartografia.region r WHERE (r.zona, r.numero) = ('02', '00'))) AS id
         WHERE EXISTS (
                   SELECT 1 FROM cartografia.municipio m
                    WHERE m.municipio_id = '040' AND ST_CoveredBy(g, m.geom))
           AND NOT EXISTS (
                   SELECT 1 FROM cartografia.region r
                    WHERE r.tipo_zona <> 'rural' AND r.geom && g AND ST_Relate(r.geom, g, '2********'))
           AND (EXISTS (SELECT 1 FROM destino) OR NOT EXISTS (
                   SELECT 1 FROM cartografia.region r
                    WHERE (r.zona, r.numero) = ('02', '00') AND r.tipo_zona <> 'rural'))
           AND NOT EXISTS (
                   SELECT 1 FROM cartografia.manzana z WHERE z.geom && g AND ST_Relate(z.geom, g, '2********'))
    )
    SELECT r.id, n::text
      FROM region r CROSS JOIN generate_series(900, 999) n
     WHERE NOT EXISTS (
               SELECT 1 FROM cartografia.manzana z WHERE z.region_id = r.id AND z.numero = n::text)
     ORDER BY n
     LIMIT 1
$$;

-- La geometría sale del borrador guardado. Solo el Director que puede autorizar esa OT
-- puede crear el sector y lo hace en la misma transacción que activa el predio.
CREATE FUNCTION cartografia.crear_sector_rural(p_ot bigint) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    g geometry;
    v_region bigint;
    v_numero text;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN;
    END IF;

    SELECT op.lotes[1] INTO g
      FROM tramites.orden_trabajo o
      JOIN tramites.tramite t USING (tramite_id)
      JOIN tramites.ot_predio op USING (ot_id)
      JOIN cartografia.predio p USING (predio_id)
     WHERE o.ot_id = p_ot AND o.estado = 'por_autorizar'
       AND t.tipo = 'alta' AND p.tipo_predio = 'rural' AND p.estado = 'en_tramite'
       AND op.rol = 'resultado' AND cardinality(op.lotes) = 1
       AND o.editor_id <> seguridad.usuario_actual() AND o.abierta_por <> seguridad.usuario_actual();
    IF g IS NULL OR NOT ST_IsValid(g) THEN
        RETURN;
    END IF;

    LOCK TABLE cartografia.manzana IN SHARE ROW EXCLUSIVE MODE;
    SELECT c.region_id, c.numero INTO v_region, v_numero FROM cartografia.candidato_sector_rural(g) c;
    IF v_numero IS NULL THEN
        RETURN;
    END IF;

    IF v_region IS NULL OR EXISTS (
        SELECT 1 FROM cartografia.region r WHERE r.region_id = v_region AND (r.zona, r.numero) = ('02', '00')
    ) THEN
        INSERT INTO cartografia.region AS r (zona, numero, nombre, tipo_zona, geom)
        VALUES ('02', '00', 'Sectores rurales sin región cartografiada', 'rural', ST_Multi(g))
        ON CONFLICT (zona, numero) DO UPDATE SET geom = ST_Multi(ST_Union(r.geom, excluded.geom))
        RETURNING region_id INTO v_region;
    END IF;

    INSERT INTO cartografia.manzana (region_id, numero, geom) VALUES (v_region, v_numero, ST_Multi(g));
END
$$;

REVOKE EXECUTE ON FUNCTION cartografia.candidato_sector_rural(geometry), cartografia.crear_sector_rural(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cartografia.candidato_sector_rural(geometry), cartografia.crear_sector_rural(bigint) TO catastro_app;

-- La aprobación de manzanas y el alta de sectores comparten el bloqueo cartográfico.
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
