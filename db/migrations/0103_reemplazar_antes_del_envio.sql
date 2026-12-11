-- #635 (RF-DOC-01, RF-DOC-02): mientras el trámite está en «recibido», lo que sube el solicitante espera en
-- «pendiente» y lo puede reemplazar o quitar. Al enviar el expediente pasa a «en revisión manual».

-- Al enviar: el solicitante pasa sus documentos de «pendiente» a revisión (el Gestor sigue con documento_cambio).
CREATE POLICY documento_envio ON tramites.documento FOR UPDATE
    USING (estado = 'pendiente'
           AND EXISTS (SELECT 1 FROM tramites.tramite t
                        WHERE t.tramite_id = documento.tramite_id
                          AND t.solicitante_id = seguridad.usuario_actual()))
    WITH CHECK (estado IN ('pendiente', 'validando', 'en_revision_manual')
                AND EXISTS (SELECT 1 FROM tramites.tramite t
                             WHERE t.tramite_id = documento.tramite_id
                               AND t.solicitante_id = seguridad.usuario_actual()));

-- Reemplazar o quitar: solo lo propio en «pendiente» de un trámite en «recibido». Lo revisado no se borra nunca.
GRANT DELETE ON tramites.documento TO catastro_app;
CREATE POLICY documento_quitar ON tramites.documento FOR DELETE
    USING (estado = 'pendiente'
           AND EXISTS (SELECT 1 FROM tramites.tramite t
                        WHERE t.tramite_id = documento.tramite_id
                          AND t.solicitante_id = seguridad.usuario_actual()
                          AND t.estado = 'recibido'));

-- Lo que se quita queda en la bitácora.
DROP TRIGGER aud_documento ON tramites.documento;
CREATE TRIGGER aud_documento AFTER INSERT OR UPDATE OR DELETE ON tramites.documento
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('documento_id');

-- Lo que ya se subió a un trámite que nadie ha enviado vuelve a esperar el envío (antes pasaba a revisión al subirse).
UPDATE tramites.documento d
   SET estado = 'pendiente'
  FROM tramites.tramite t
 WHERE t.tramite_id = d.tramite_id
   AND t.estado = 'recibido'
   AND NOT t.de_oficio
   AND d.estado = 'en_revision_manual';
