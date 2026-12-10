-- =====================================================================
-- 0088 — Consulta de vigencia de la INE (DIO-8, RF-DOC-03)
-- Qué respondió el proveedor, quién preguntó y cuándo. Es append-only y no
-- decide nada: el documento lo aprueba o rechaza el Gestor (RF-DOC-05).
-- Los números, la CURP y el nombre de la credencial se usan para preguntar y comparar; no se guardan.
-- =====================================================================
CREATE TABLE tramites.consulta_ine (
    consulta_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    documento_id   bigint NOT NULL REFERENCES tramites.documento,
    consultado_por bigint NOT NULL REFERENCES seguridad.usuario,
    resultado      text NOT NULL CHECK (resultado IN ('vigente', 'no_vigente', 'no_encontrada')),
    simulada       boolean NOT NULL,
    coincide_curp   boolean NOT NULL,
    coincide_nombre boolean NOT NULL,
    creado_en      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX consulta_ine_documento_ix ON tramites.consulta_ine (documento_id, consulta_id DESC);
COMMENT ON COLUMN tramites.consulta_ine.simulada IS 'La respondió el simulador, no un proveedor: no dice nada de una credencial real.';

ALTER TABLE tramites.consulta_ine ENABLE ROW LEVEL SECURITY;

-- Las mismas reglas que tramites.documento_revision (0045).
CREATE POLICY consulta_ine_ver ON tramites.consulta_ine FOR SELECT
    USING (seguridad.rol_actual() IN ('GES', 'DIR')
           AND EXISTS (SELECT 1 FROM tramites.documento d WHERE d.documento_id = consulta_ine.documento_id));
CREATE POLICY consulta_ine_alta ON tramites.consulta_ine FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES'
                AND consultado_por = seguridad.usuario_actual()
                AND EXISTS (SELECT 1 FROM tramites.documento d JOIN tramites.tramite t USING (tramite_id)
                             WHERE d.documento_id = consulta_ine.documento_id
                               AND t.solicitante_id <> seguridad.usuario_actual()));

GRANT SELECT, INSERT ON tramites.consulta_ine TO catastro_app;
GRANT USAGE ON SEQUENCE tramites.consulta_ine_consulta_id_seq TO catastro_app;
