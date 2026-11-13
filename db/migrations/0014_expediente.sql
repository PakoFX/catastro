-- RF-DOC-01/05: expediente del trámite. Ve los documentos quien ve el trámite;
-- sube el solicitante; revisa ventanilla (o el sistema, al validar).
ALTER TABLE tramites.documento ENABLE ROW LEVEL SECURITY;

CREATE POLICY documento_ver ON tramites.documento FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = documento.tramite_id));

CREATE POLICY documento_alta ON tramites.documento FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t
                         WHERE t.tramite_id = documento.tramite_id
                           AND t.solicitante_id = seguridad.usuario_actual())
                AND estado IN ('pendiente', 'validando', 'en_revision_manual'));

-- Revisar (aprobar/rechazar) solo ventanilla o el sistema; el solicitante nunca.
CREATE POLICY documento_cambio ON tramites.documento FOR UPDATE
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'VEN'));

CREATE TRIGGER aud_documento AFTER INSERT OR UPDATE ON tramites.documento
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('documento_id');
