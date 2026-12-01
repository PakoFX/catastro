-- =====================================================================
-- 0044 · La constancia se acepta con un código (RF-TRA-12)
-- El solicitante acepta su solicitud con el código de 6 dígitos que le
-- llega al correo: 3 envíos y 5 intentos. Sin aceptar no pasa a revisión.
-- =====================================================================
CREATE TABLE tramites.aceptacion (
    tramite_id  bigint PRIMARY KEY REFERENCES tramites.tramite,
    codigo_hash bytea,
    vence       timestamptz,
    envios      smallint NOT NULL DEFAULT 0 CHECK (envios <= 3),
    intentos    smallint NOT NULL DEFAULT 0 CHECK (intentos <= 5),
    aceptada_en timestamptz
);
ALTER TABLE tramites.aceptacion ENABLE ROW LEVEL SECURITY;
CREATE POLICY aceptacion_ver ON tramites.aceptacion FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = aceptacion.tramite_id));
CREATE POLICY aceptacion_alta ON tramites.aceptacion FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = aceptacion.tramite_id AND t.solicitante_id = seguridad.usuario_actual()));
CREATE POLICY aceptacion_cambio ON tramites.aceptacion FOR UPDATE
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = aceptacion.tramite_id AND t.solicitante_id = seguridad.usuario_actual()));
GRANT SELECT, INSERT, UPDATE ON tramites.aceptacion TO catastro_app;

-- Las que ya pasaron de «recibido» no se detienen.
INSERT INTO tramites.aceptacion (tramite_id, aceptada_en)
SELECT tramite_id, now() FROM tramites.tramite WHERE tipo = 'no_adeudo' AND estado <> 'recibido';
