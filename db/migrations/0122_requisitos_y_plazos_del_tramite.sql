-- #629 (RF-DOC-01): cada trámite guarda los requisitos que había cuando se creó; cambiar el catálogo solo alcanza a los
-- trámites nuevos. Se copian todos los de su tipo: los de persona o motivo se filtran al leer, como antes.
CREATE TABLE tramites.requisito_del_tramite (
    tramite_id        bigint NOT NULL REFERENCES tramites.tramite ON DELETE CASCADE,
    tipo_documento_id smallint NOT NULL REFERENCES catalogo.tipo_documento,
    tipo_persona      catalogo.tipo_persona,
    obligatorio       boolean NOT NULL,
    condicion         text,
    motivos           text[],
    PRIMARY KEY (tramite_id, tipo_documento_id)
);
ALTER TABLE tramites.requisito_del_tramite ENABLE ROW LEVEL SECURITY;
CREATE POLICY requisito_del_tramite_ver ON tramites.requisito_del_tramite FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = requisito_del_tramite.tramite_id));
GRANT SELECT ON tramites.requisito_del_tramite TO catastro_app;

CREATE FUNCTION tramites.fn_guardar_requisitos() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, tipo_persona, obligatorio, condicion, motivos)
    SELECT NEW.tramite_id, r.tipo_documento_id, r.tipo_persona, r.obligatorio, r.condicion, r.motivos
      FROM catalogo.requisito_tramite r WHERE r.tipo_tramite = NEW.tipo;
    RETURN NULL;
END $$;
CREATE TRIGGER guardar_requisitos AFTER INSERT ON tramites.tramite
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_guardar_requisitos();

INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, tipo_persona, obligatorio, condicion, motivos)
SELECT t.tramite_id, r.tipo_documento_id, r.tipo_persona, r.obligatorio, r.condicion, r.motivos
  FROM tramites.tramite t JOIN catalogo.requisito_tramite r ON r.tipo_tramite = t.tipo;

-- #629 (RF-TRA-04): un día inhábil nuevo dentro del plazo de un trámite abierto recorre su fecha límite al siguiente
-- día hábil, para que conserve sus 15 días hábiles. Quitar un día inhábil no acorta plazos ya avisados.
CREATE FUNCTION tramites.fn_recorrer_plazos() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    UPDATE tramites.tramite t
       SET fecha_limite = (SELECT min(g.d)::date
                             FROM generate_series(t.fecha_limite + 1, t.fecha_limite + 60, interval '1 day') AS g(d)
                            WHERE extract(isodow FROM g.d) < 6
                              AND NOT EXISTS (SELECT 1 FROM catalogo.dia_inhabil i WHERE i.fecha = g.d::date))
     WHERE t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado')
       AND NEW.fecha > (t.fecha_solicitud AT TIME ZONE 'America/Mexico_City')::date
       AND NEW.fecha <= t.fecha_limite;
    RETURN NULL;
END $$;
CREATE TRIGGER recorrer_plazos AFTER INSERT ON catalogo.dia_inhabil
    FOR EACH ROW WHEN (extract(isodow FROM NEW.fecha) < 6) EXECUTE FUNCTION tramites.fn_recorrer_plazos();
