-- #639 (RF-MOV-02, RF-MOV-09): en un cambio de propietario se puede oponer cada quien que tenga derecho, una vez por
-- persona. `tramites.oposicion` se queda con el plazo (uno por trámite) y cada oposición va en su renglón, con su
-- propia resolución y espera.
CREATE TABLE tramites.oposicion_presentada (
    oposicion_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id        bigint NOT NULL REFERENCES tramites.oposicion,
    persona_id        bigint NOT NULL REFERENCES padron.persona,
    motivo            text NOT NULL,
    opuesta_en        timestamptz NOT NULL DEFAULT now(),
    registrada_por    bigint REFERENCES seguridad.usuario,    -- el Gestor, si se opuso en ventanilla
    a_favor           text CHECK (a_favor IN ('comprador', 'propietario')),
    motivo_resolucion text,
    resuelta_por      bigint REFERENCES seguridad.usuario,
    resuelta_en       timestamptz,
    espera            text CHECK (espera IN ('pruebas', 'juez')),
    espera_motivo     text,
    espera_hasta      date,
    UNIQUE (tramite_id, persona_id),
    CONSTRAINT resolucion_completa CHECK ((a_favor IS NULL) = (resuelta_en IS NULL)),
    CONSTRAINT espera_con_motivo CHECK (espera IS NULL OR espera_motivo IS NOT NULL),
    CONSTRAINT pruebas_con_fecha CHECK (espera IS DISTINCT FROM 'pruebas' OR espera_hasta IS NOT NULL)
);
-- Se inserta solo con las funciones de abajo, que comprueban quién se puede oponer.
GRANT SELECT, UPDATE ON tramites.oposicion_presentada TO catastro_app;

INSERT INTO tramites.oposicion_presentada (tramite_id, persona_id, motivo, opuesta_en, registrada_por, a_favor,
                                           motivo_resolucion, resuelta_por, resuelta_en, espera, espera_motivo, espera_hasta)
SELECT tramite_id, persona_id, motivo, opuesta_en, registrada_por, a_favor, motivo_resolucion, resuelta_por, resuelta_en,
       espera, espera_motivo, espera_hasta
  FROM tramites.oposicion WHERE persona_id IS NOT NULL;

ALTER TABLE tramites.oposicion
    DROP COLUMN persona_id, DROP COLUMN motivo, DROP COLUMN opuesta_en, DROP COLUMN registrada_por, DROP COLUMN a_favor,
    DROP COLUMN motivo_resolucion, DROP COLUMN resuelta_por, DROP COLUMN resuelta_en, DROP COLUMN espera,
    DROP COLUMN espera_motivo, DROP COLUMN espera_hasta;

-- Igual que en la 0085; `opuesta` es ahora si ya se opuso quien consulta, sin importar las de los demás.
CREATE OR REPLACE FUNCTION tramites.oposiciones_pendientes()
RETURNS TABLE (folio text, clave text, comprador text, plazo date, opuesta boolean, vecino boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT t.folio, p.clave_catastral::text,
           CASE WHEN d.dueno THEN concat_ws(' ', pe.nombres, pe.apellido_paterno, pe.apellido_materno, pe.razon_social) END,
           o.plazo, mia.oposicion_id IS NOT NULL, NOT d.dueno
      FROM tramites.oposicion o
      JOIN tramites.tramite t USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
      JOIN cartografia.predio p ON p.predio_id = tp.predio_id
      JOIN padron.persona pe ON pe.persona_id = t.titular_id
      LEFT JOIN tramites.oposicion_presentada mia ON mia.tramite_id = t.tramite_id AND mia.persona_id = seguridad.persona_actual()
     CROSS JOIN LATERAL (
           SELECT EXISTS (SELECT 1 FROM padron.propietario_predio pp
                           WHERE pp.predio_id = tp.predio_id AND pp.persona_id = seguridad.persona_actual()
                             AND upper_inf(pp.vigencia)) AS dueno) d
     WHERE (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND mia.a_favor IS NULL
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
     ORDER BY o.plazo
$$;

-- Igual que en la 0078; antes bastaba una oposición de quien fuera para cerrarles el paso a los demás.
CREATE OR REPLACE FUNCTION tramites.oponerse(p_folio text, p_motivo text)
RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
BEGIN
    SELECT t.tramite_id, tp.predio_id, o.plazo INTO v_tramite, v_predio, v_plazo
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario'
       AND (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       AND t.titular_id IS DISTINCT FROM seguridad.persona_actual()
       AND tramites.puede_oponerse(tp.predio_id, seguridad.persona_actual())
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    ELSIF EXISTS (SELECT 1 FROM tramites.oposicion_presentada
                   WHERE tramite_id = v_tramite AND persona_id = seguridad.persona_actual()) THEN
        RETURN 'Ya registraste tu oposición';
    ELSIF v_plazo < catalogo.hoy() THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    INSERT INTO tramites.oposicion_presentada (tramite_id, persona_id, motivo)
    VALUES (v_tramite, seguridad.persona_actual(), p_motivo);
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION tramites.oponerse_en_ventanilla(p_folio text, p_identificador text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
    v_titular bigint;
    v_persona bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT t.tramite_id, tp.predio_id, o.plazo, t.titular_id INTO v_tramite, v_predio, v_plazo, v_titular
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario' AND t.solicitante_id <> seguridad.usuario_actual()
       AND (t.estado = 'por_autorizar' OR EXISTS (SELECT 1 FROM tramites.orden_trabajo w
                                                  WHERE w.tramite_id = t.tramite_id AND w.estado::text = 'devuelta'))
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT pe.persona_id INTO v_persona
      FROM padron.persona pe
     WHERE (pe.curp = p_identificador OR pe.rfc = p_identificador)
       AND pe.persona_id IS DISTINCT FROM v_titular
       AND tramites.puede_oponerse(v_predio, pe.persona_id)
     LIMIT 1;
    IF v_persona IS NULL THEN
        RETURN 'Esa persona no es dueña vigente del predio ni de uno colindante';
    ELSIF EXISTS (SELECT 1 FROM tramites.oposicion_presentada WHERE tramite_id = v_tramite AND persona_id = v_persona) THEN
        RETURN 'Esa persona ya registró su oposición';
    ELSIF v_plazo < catalogo.hoy() THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    INSERT INTO tramites.oposicion_presentada (tramite_id, persona_id, motivo, registrada_por)
    VALUES (v_tramite, v_persona, p_motivo, seguridad.usuario_actual());
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;
