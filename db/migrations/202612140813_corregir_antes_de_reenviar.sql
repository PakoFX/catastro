-- #993 (RF-DOC-01): en «observaciones» lo corregido espera en «pendiente» hasta que el solicitante pulse «Enviar a
-- revisión», como antes del primer envío (#635). Mientras tanto lo puede cambiar o quitar: la política que solo dejaba
-- quitar en «recibido» también lo permite en «observaciones». Lo rechazado, aprobado o en revisión no se borra nunca.
-- Lo que ya se había subido a un trámite en observaciones sigue en revisión: cuenta como entregado al enviarlo.
--
-- Si se revierte: se vuelve a crear la política con t.estado = 'recibido' y lo que espera en «pendiente» de un trámite
-- en observaciones se pasa a 'en_revision_manual'.
DROP POLICY documento_quitar ON tramites.documento;
CREATE POLICY documento_quitar ON tramites.documento FOR DELETE
    USING (estado = 'pendiente'
           AND EXISTS (SELECT 1 FROM tramites.tramite t
                        WHERE t.tramite_id = documento.tramite_id
                          AND t.solicitante_id = seguridad.usuario_actual()
                          AND t.estado IN ('recibido', 'observaciones')));
