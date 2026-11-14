-- Editor cartográfico (RF-EDI-01..04) y alta de predio en línea (RF-MOV-01, RF-MAP-05).

-- 1) El ciudadano da de alta su predio en trámite: sin geometría ni clave hasta que el
--    Director autorice el trazo. Solo él (y el personal) lo ve: RF-MOV-01.
ALTER TABLE cartografia.predio
    ADD COLUMN solicitado_por bigint REFERENCES seguridad.usuario DEFAULT seguridad.usuario_actual(),
    ADD COLUMN domicilio_declarado text;

CREATE POLICY predio_alta_ciudadano ON cartografia.predio FOR INSERT
    WITH CHECK (seguridad.rol_actual() IN ('CIU', 'NOT') AND estado = 'en_tramite' AND geom IS NULL
                AND solicitado_por = seguridad.usuario_actual());
CREATE POLICY predio_alta_ver ON cartografia.predio FOR SELECT
    USING (estado = 'en_tramite' AND solicitado_por = seguridad.usuario_actual());

-- 2) Requisitos del alta: escritura y croquis siempre; INE o acta y poder según la persona.
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a)
VALUES ('CROQUIS', 'Croquis de localización', 'ambas');
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio)
SELECT 'alta'::catalogo.tipo_tramite, tipo_documento_id, aplica_a::text::catalogo.tipo_persona, true
  FROM catalogo.tipo_documento WHERE clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER')
UNION ALL
SELECT 'alta'::catalogo.tipo_tramite, tipo_documento_id, NULL, true
  FROM catalogo.tipo_documento WHERE clave IN ('ESCRITURA', 'CROQUIS');

-- 3) Motivo con que el Director regresa un trazo al editor.
ALTER TABLE tramites.orden_trabajo ADD COLUMN observaciones text;

-- 4) Validación de un trazo sin guardarlo (las mismas reglas que fn_predio_geom, que
--    vuelve a correr al autorizar). Para el editor en vivo y para guardar el borrador.
CREATE FUNCTION cartografia.validar_trazo(g geometry, p_predio bigint)
RETURNS TABLE (area_m2 numeric, dentro_municipio boolean, manzana_id bigint, manzana text, traslape text)
LANGUAGE sql STABLE AS $$
    SELECT round(ST_Area(ST_Transform(g, 32615))::numeric, 2),
           EXISTS (SELECT 1 FROM cartografia.municipio m WHERE m.municipio_id = '040' AND ST_CoveredBy(g, m.geom)),
           z.manzana_id, z.numero::text,
           (SELECT coalesce(p.clave_catastral::text, 'en trámite ' || p.predio_id)
              FROM cartografia.predio p
             WHERE p.predio_id <> p_predio AND p.estado <> 'baja' AND p.nivel = '00'
               AND p.geom && g AND ST_Relate(p.geom, g, '2********')
             LIMIT 1)
      FROM (SELECT 1) uno
      LEFT JOIN LATERAL (SELECT z.manzana_id, z.numero FROM cartografia.manzana z
                          WHERE z.geom && g AND ST_CoveredBy(g, ST_Buffer(z.geom::geography, 0.5)::geometry)
                          LIMIT 1) z ON true
$$;
GRANT EXECUTE ON FUNCTION cartografia.validar_trazo(geometry, bigint) TO catastro_app;

-- 5) El editor ve el trámite de sus órdenes (folio y titular); no lo modifica.
DROP POLICY tramite_ver ON tramites.tramite;
CREATE POLICY tramite_ver ON tramites.tramite FOR SELECT
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'VEN', 'DIR', 'CAJ', 'ANA', 'EDI')
           OR solicitante_id = seguridad.usuario_actual());
