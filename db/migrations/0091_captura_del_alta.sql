-- =====================================================================
-- 0091 · El Gestor captura uso y construcciones en la visita del alta
-- (MIG-12, #311; RF-TRA-11, RF-MOV-01, RF-MOV-08)
-- Un alta terminaba con el predio en uso «Indefinido» y sin construcciones:
-- nadie las capturaba. Decisión de Pako (2026-12-09): el ciudadano declara
-- de forma opcional qué hay en el terreno (0079), pero solo vale lo que
-- captura el Gestor. Se usa la misma captura de la cédula
-- (tramites.captura_cedula): el Gestor la guarda mientras el alta espera el
-- trazo, y al autorizar la orden el Director la aplica al predio nuevo con
-- tramites.aplicar_captura, igual que al firmar una cédula. Solo cambia el
-- tipo de trámite que admite; lo demás es el texto de la 0043.
-- =====================================================================

CREATE OR REPLACE FUNCTION tramites.aplicar_captura(p_tramite bigint) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    d jsonb;
    v_predio bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RAISE EXCEPTION 'solo el Director aplica la captura' USING ERRCODE = 'P0020';
    END IF;
    -- Solo al firmar esa cédula o al autorizar esa alta (MIG-12): ya está emitida y la autorizó quien llama.
    UPDATE tramites.captura_cedula c SET aplicada_en = now()
      FROM tramites.tramite t
     WHERE c.tramite_id = p_tramite AND t.tramite_id = p_tramite AND t.tipo IN ('cedula', 'alta') AND t.estado = 'emitido'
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
