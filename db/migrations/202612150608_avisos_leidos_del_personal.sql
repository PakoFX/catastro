-- #1051: la campana del personal recalcula sus avisos en cada consulta (asignaciones de 3 días, correcciones, trámites
-- nuevos, urgentes) y no sabía qué había visto cada quien: el contador no bajaba al abrir el aviso ni al atender el
-- caso. Aquí queda, por persona y trámite, la última vez que lo abrió; un aviso anterior a esa hora ya está leído.
-- #1037: lo mismo vale para el aviso del Director de los cobros por autorizar.
--
-- Si se revierte: DROP TABLE tramites.aviso_leido. Los avisos vuelven a contarse todos.
CREATE TABLE tramites.aviso_leido (
    usuario_id bigint      NOT NULL REFERENCES seguridad.usuario,
    tramite_id bigint      NOT NULL REFERENCES tramites.tramite ON DELETE CASCADE,
    leido_en   timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (usuario_id, tramite_id)
);

-- Cada quien ve y marca solo lo suyo.
ALTER TABLE tramites.aviso_leido ENABLE ROW LEVEL SECURITY;
CREATE POLICY aviso_leido_propio ON tramites.aviso_leido FOR ALL
    USING (usuario_id = seguridad.usuario_actual())
    WITH CHECK (usuario_id = seguridad.usuario_actual());
GRANT SELECT, INSERT, UPDATE ON tramites.aviso_leido TO catastro_app;
