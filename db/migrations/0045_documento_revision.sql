-- =====================================================================
-- 0045 — Historial de revisión de documentos (RF-DOC-07)
-- Cada aprobación o rechazo manual queda registrado con su Gestor,
-- su fecha y su motivo. Es append-only: no se actualiza ni se borra.
-- Las revisiones anteriores a esta migración no se reconstruyen.
-- =====================================================================
CREATE TABLE tramites.documento_revision (
    revision_id  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    documento_id bigint NOT NULL REFERENCES tramites.documento,
    revisado_por bigint NOT NULL REFERENCES seguridad.usuario,
    resultado    catalogo.estado_documento NOT NULL,
    motivo       text,
    creado_en    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT documento_revision_resultado CHECK (resultado IN ('aprobado_manual', 'rechazado')),
    CONSTRAINT documento_revision_rechazo_con_motivo CHECK (
        resultado <> 'rechazado' OR (motivo IS NOT NULL AND btrim(motivo) <> '')),
    CONSTRAINT documento_revision_aprobado_sin_motivo CHECK (
        resultado <> 'aprobado_manual' OR motivo IS NULL)
);
CREATE INDEX documento_revision_documento_ix ON tramites.documento_revision (documento_id, creado_en);

ALTER TABLE tramites.documento_revision ENABLE ROW LEVEL SECURITY;

-- GES y DIR ven el historial de los trámites que ya pueden ver (tramite_ver).
CREATE POLICY documento_revision_ver ON tramites.documento_revision FOR SELECT
    USING (seguridad.rol_actual() IN ('GES', 'DIR')
           AND EXISTS (SELECT 1 FROM tramites.documento d
                        WHERE d.documento_id = documento_revision.documento_id));

-- Solo GES registra revisiones, siempre a su nombre y nunca de su propio trámite.
CREATE POLICY documento_revision_alta ON tramites.documento_revision FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES'
                AND revisado_por = seguridad.usuario_actual()
                AND EXISTS (SELECT 1
                              FROM tramites.documento d
                              JOIN tramites.tramite t USING (tramite_id)
                             WHERE d.documento_id = documento_revision.documento_id
                               AND t.solicitante_id <> seguridad.usuario_actual()));

GRANT SELECT, INSERT ON tramites.documento_revision TO catastro_app;
GRANT USAGE ON SEQUENCE tramites.documento_revision_revision_id_seq TO catastro_app;

-- El trigger de 0040 impide que un Gestor cambie el estado de un caso que lleva otro.
-- La revisión de un documento sí puede mover el trámite (por ejemplo, al aprobar el
-- último requisito). Se permite ese cambio solo si en la misma transacción quedó
-- registrada una revisión del usuario actual; los demás pasos siguen bloqueados.
CREATE OR REPLACE FUNCTION tramites.fn_caso_de_otro() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF seguridad.rol_actual() = 'GES' AND NEW.estado IS DISTINCT FROM OLD.estado
       AND OLD.asignado_a IS NOT NULL AND OLD.asignado_a <> seguridad.usuario_actual()
       AND OLD.solicitante_id <> seguridad.usuario_actual()
       AND NOT EXISTS (
           SELECT 1
             FROM tramites.documento_revision r
             JOIN tramites.documento d USING (documento_id)
            WHERE d.tramite_id = NEW.tramite_id
              AND r.revisado_por = seguridad.usuario_actual()
              AND r.creado_en = now()
       ) THEN
        RAISE EXCEPTION 'este caso lo lleva otro gestor' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
