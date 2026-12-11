-- #696 (RF-VAL-01): el Director anula un valor de suelo o de construcción ya aprobado que aún no entra en vigor.
-- Antes no había forma de corregir un valor futuro: una propuesta nueva con fecha anterior chocaba con él (409).
-- Al anular, el valor futuro se borra (nunca valió) y el que regía antes vuelve a valer hasta donde llegaba el anulado.

ALTER TABLE catalogo.propuesta_valor
    ADD COLUMN anulada_por bigint REFERENCES seguridad.usuario (usuario_id),
    ADD COLUMN anulada_en timestamptz,
    ADD COLUMN motivo_anulacion text;

ALTER TABLE catalogo.propuesta_valor DROP CONSTRAINT propuesta_valor_estado_check;
ALTER TABLE catalogo.propuesta_valor ADD CONSTRAINT propuesta_valor_estado_check
    CHECK (estado IN ('por_autorizar', 'aprobada', 'devuelta', 'rechazada', 'anulada'));
ALTER TABLE catalogo.propuesta_valor ADD CONSTRAINT anulacion_completa
    CHECK ((estado = 'anulada') = (anulada_por IS NOT NULL AND anulada_en IS NOT NULL AND length(trim(motivo_anulacion)) >= 5));

CREATE FUNCTION catalogo.anular_propuesta(p_id bigint, p_motivo text) RETURNS text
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
         WHERE t.colonia_id = (v.datos ->> 'colonia_id')::bigint AND lower(s.vigencia) = v.desde;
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

REVOKE EXECUTE ON FUNCTION catalogo.anular_propuesta(bigint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION catalogo.anular_propuesta(bigint, text) TO catastro_app;
