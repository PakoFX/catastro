-- =====================================================================
-- 0043 · Propuestas de zonas y valores (RF-VAL-01) y captura de la cédula
-- (RF-TRA-11). GES propone o captura; DIR aprueba o firma; hasta entonces
-- nada cambia en el padrón ni en los avalúos.
-- =====================================================================

CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo|cobro|identidad|valor):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|valor:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|valor:proponer|movimiento:abrir|predio:trazar|ot:abrir|cedula:editar):'
        ELSE false END
$$;
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('valor:proponer:todos',  'Proponer zonas, manzanas, servicios y valores'),
    ('valor:autorizar:todos', 'Aprobar, devolver o rechazar zonas, manzanas, servicios y valores');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES ('GES', 'valor:proponer:todos'), ('DIR', 'valor:autorizar:todos')) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave;

-- 1) Propuestas -----------------------------------------------------------
CREATE TABLE catalogo.propuesta_valor (
    propuesta_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo            text NOT NULL CHECK (tipo IN ('suelo', 'construccion', 'zona', 'servicio', 'manzana')),
    datos           jsonb NOT NULL,
    descripcion     text NOT NULL,
    motivo          text NOT NULL CHECK (length(trim(motivo)) >= 5),
    desde           date NOT NULL,
    afectados       integer NOT NULL,
    propuesta_por   bigint NOT NULL REFERENCES seguridad.usuario,
    propuesta_en    timestamptz NOT NULL DEFAULT now(),
    estado          text NOT NULL DEFAULT 'por_autorizar' CHECK (estado IN ('por_autorizar', 'aprobada', 'devuelta', 'rechazada')),
    decidida_por    bigint REFERENCES seguridad.usuario,
    decidida_en     timestamptz,
    motivo_decision text,
    CONSTRAINT decide_otra_persona CHECK (decidida_por IS NULL OR decidida_por <> propuesta_por),
    CONSTRAINT decision_completa CHECK ((estado = 'por_autorizar') = (decidida_por IS NULL)),
    CONSTRAINT negativa_con_motivo CHECK (estado NOT IN ('devuelta', 'rechazada') OR length(trim(motivo_decision)) >= 5)
);
CREATE INDEX propuesta_valor_estado_ix ON catalogo.propuesta_valor (estado, propuesta_id DESC);
ALTER TABLE catalogo.propuesta_valor ENABLE ROW LEVEL SECURITY;
CREATE POLICY propuesta_ver ON catalogo.propuesta_valor FOR SELECT USING (seguridad.rol_actual() IN ('GES', 'DIR'));
CREATE POLICY propuesta_alta ON catalogo.propuesta_valor FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND propuesta_por = seguridad.usuario_actual() AND estado = 'por_autorizar');
GRANT SELECT, INSERT ON catalogo.propuesta_valor TO catastro_app;
GRANT USAGE ON SEQUENCE catalogo.propuesta_valor_propuesta_id_seq TO catastro_app;
CREATE TRIGGER aud_propuesta_valor AFTER INSERT OR UPDATE ON catalogo.propuesta_valor
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('propuesta_id');

-- Predios que cambian si se aprueba. NULL si el objetivo no existe.
CREATE FUNCTION catalogo.impacto_propuesta(p_tipo text, p_datos jsonb) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE p_tipo
        WHEN 'suelo' THEN (SELECT count(p.predio_id)::int FROM cartografia.colonia c
                             LEFT JOIN cartografia.tramo_calle t USING (colonia_id)
                             LEFT JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE c.colonia_id = (p_datos ->> 'colonia_id')::bigint GROUP BY c.colonia_id)
        WHEN 'servicio' THEN (SELECT count(p.predio_id)::int FROM cartografia.colonia c
                             LEFT JOIN cartografia.tramo_calle t USING (colonia_id)
                             LEFT JOIN cartografia.predio p ON p.tramo_frente_id = t.tramo_id AND p.estado <> 'baja'
                            WHERE c.colonia_id = (p_datos ->> 'colonia_id')::bigint GROUP BY c.colonia_id)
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

-- Por qué no se puede una manzana nueva.
CREATE FUNCTION cartografia.motivo_no_manzana(p_region bigint, p_numero text, g geometry) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT CASE
        WHEN NOT ST_IsValid(g) THEN 'El polígono se cruza consigo mismo'
        WHEN EXISTS (SELECT 1 FROM cartografia.manzana WHERE region_id = p_region AND numero = p_numero) THEN 'Esa región ya tiene una manzana con ese número'
        WHEN NOT EXISTS (SELECT 1 FROM cartografia.region r WHERE r.region_id = p_region AND ST_CoveredBy(g, ST_Buffer(r.geom::geography, 1)::geometry)) THEN 'La manzana sale de su región'
        WHEN EXISTS (SELECT 1 FROM cartografia.manzana z WHERE z.geom && g AND ST_Relate(z.geom, g, '2********')) THEN 'Se encima con otra manzana'
    END
$$;

-- El Director decide; al aprobar se aplica todo en la misma transacción. Regresa el motivo si no se puede.
CREATE FUNCTION catalogo.decidir_propuesta(p_id bigint, p_estado text, p_motivo text) RETURNS text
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
       SET estado = p_estado, decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = p_motivo
     WHERE propuesta_id = p_id;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION catalogo.impacto_propuesta(text, jsonb), cartografia.motivo_no_manzana(bigint, text, geometry), catalogo.decidir_propuesta(bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION catalogo.impacto_propuesta(text, jsonb), cartografia.motivo_no_manzana(bigint, text, geometry), catalogo.decidir_propuesta(bigint, text, text) TO catastro_app;

-- Nadie cambia valores ni zonas con un UPDATE directo: solo lo aprobado (la función corre como dueño de la tabla).
REVOKE INSERT, UPDATE ON cartografia.valor_suelo, cartografia.servicio_tramo, cartografia.region, cartografia.manzana FROM catastro_app;

-- 2) Captura de la cédula -------------------------------------------------
CREATE TABLE tramites.captura_cedula (
    tramite_id    bigint PRIMARY KEY REFERENCES tramites.tramite,
    datos         jsonb NOT NULL,
    capturada_por bigint NOT NULL REFERENCES seguridad.usuario,
    capturada_en  timestamptz NOT NULL DEFAULT now(),
    aplicada_en   timestamptz
);
ALTER TABLE tramites.captura_cedula ENABLE ROW LEVEL SECURITY;
CREATE POLICY captura_ver ON tramites.captura_cedula FOR SELECT USING (seguridad.rol_actual() IN ('GES', 'DIR'));
CREATE POLICY captura_alta ON tramites.captura_cedula FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND capturada_por = seguridad.usuario_actual() AND aplicada_en IS NULL);
CREATE POLICY captura_cambio ON tramites.captura_cedula FOR UPDATE
    USING (seguridad.rol_actual() = 'GES' AND aplicada_en IS NULL)
    WITH CHECK (seguridad.rol_actual() = 'GES' AND capturada_por = seguridad.usuario_actual() AND aplicada_en IS NULL);
GRANT SELECT, INSERT, UPDATE ON tramites.captura_cedula TO catastro_app;
CREATE TRIGGER aud_captura_cedula AFTER INSERT OR UPDATE ON tramites.captura_cedula
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('tramite_id');

-- Al firmar el Director, lo capturado pasa al predio. Las construcciones anteriores no se borran: dejan de ser vigentes.
CREATE FUNCTION tramites.aplicar_captura(p_tramite bigint) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    d jsonb;
    v_predio bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RAISE EXCEPTION 'solo el Director aplica la captura' USING ERRCODE = 'P0020';
    END IF;
    -- Solo al firmar esa cédula: ya está emitida y la autorizó quien llama.
    UPDATE tramites.captura_cedula c SET aplicada_en = now()
      FROM tramites.tramite t
     WHERE c.tramite_id = p_tramite AND t.tramite_id = p_tramite AND t.tipo = 'cedula' AND t.estado = 'emitido'
       AND t.autorizado_por = seguridad.usuario_actual()
       AND c.aplicada_en IS NULL AND c.capturada_por <> seguridad.usuario_actual() RETURNING c.datos INTO d;
    IF d IS NULL THEN
        RETURN;
    END IF;
    SELECT predio_id INTO v_predio FROM tramites.tramite_predio WHERE tramite_id = p_tramite ORDER BY predio_id LIMIT 1;
    UPDATE cartografia.predio
       SET uso = (d ->> 'uso')::catalogo.uso_predio,
           estado_fisico = (d ->> 'estado_fisico')::catalogo.estado_fisico,
           tipo_suelo = (d ->> 'tipo_suelo')::catalogo.tipo_suelo
     WHERE predio_id = v_predio;
    -- Solo los del terreno: los de construcción no se capturan aquí.
    DELETE FROM cartografia.predio_coeficiente pc USING catalogo.coeficiente c
     WHERE pc.predio_id = v_predio AND c.coeficiente_id = pc.coeficiente_id AND c.aplica_a = 'terreno';
    INSERT INTO cartografia.predio_coeficiente (predio_id, coeficiente_id)
    SELECT v_predio, x::smallint FROM jsonb_array_elements_text(d -> 'coeficientes') x ON CONFLICT DO NOTHING;
    -- Lo que no cambió se queda como está; lo que cambió deja la versión anterior sin vigencia y conserva su geometría.
    WITH c AS (
        SELECT nullif(x ->> 'id', '')::bigint AS id, (x ->> 'tipologia_id')::smallint AS tipologia_id, x ->> 'estado' AS estado, x ->> 'terminacion' AS terminacion,
               (x ->> 'anio')::smallint AS anio, (x ->> 'area_m2')::numeric AS area_m2, (x ->> 'niveles')::smallint AS niveles
          FROM jsonb_array_elements(d -> 'construcciones') x),
    igual AS (
        SELECT v.construccion_id FROM cartografia.construccion v JOIN c ON c.id = v.construccion_id
         WHERE v.predio_id = v_predio AND v.vigente
           AND (v.tipologia_id, v.estado_conservacion, v.terminacion_obra, v.anio_construccion, v.area_m2, v.niveles)
             = (c.tipologia_id, c.estado, c.terminacion, c.anio, c.area_m2, c.niveles)),
    cerradas AS (
        UPDATE cartografia.construccion v SET vigente = false
         WHERE v.predio_id = v_predio AND v.vigente AND v.construccion_id NOT IN (SELECT construccion_id FROM igual)
        RETURNING v.construccion_id, v.geom)
    INSERT INTO cartografia.construccion (predio_id, tipologia_id, estado_conservacion, terminacion_obra, anio_construccion, area_m2, niveles, geom)
    SELECT v_predio, c.tipologia_id, c.estado, c.terminacion, c.anio, c.area_m2, c.niveles, x.geom
      FROM c LEFT JOIN cerradas x ON x.construccion_id = c.id
     WHERE c.id IS NULL OR c.id NOT IN (SELECT construccion_id FROM igual);
END $$;
REVOKE EXECUTE ON FUNCTION tramites.aplicar_captura(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.aplicar_captura(bigint) TO catastro_app;

-- Coeficientes de referencia del prototipo, por si el catálogo está vacío.
INSERT INTO catalogo.coeficiente (causa, aplica_a, clave, factor)
SELECT v.causa, 'terreno', v.clave, v.factor
  FROM (VALUES ('esquina', 'comercial', 1.1500), ('esquina', 'habitacional', 1.0500), ('frente', 'menor a 7 m', 0.9000),
               ('profundidad', 'mayor a 3 veces el frente', 0.9000), ('topografia', 'pendiente fuerte', 0.8500)) AS v(causa, clave, factor)
 WHERE NOT EXISTS (SELECT 1 FROM catalogo.coeficiente);
