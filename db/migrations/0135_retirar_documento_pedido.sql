-- #766: el Gestor retira el documento que pidió por error, mientras el solicitante no haya subido nada de ese tipo
-- desde que se pidió. Lo comprueba también la base: solo el Gestor borra, y solo una petición sin entrega.
GRANT DELETE ON tramites.documento_solicitado TO catastro_app;
CREATE POLICY solicitado_retirar ON tramites.documento_solicitado FOR DELETE
    USING ((SELECT seguridad.rol_actual()) = 'GES'
           AND NOT EXISTS (SELECT 1 FROM tramites.documento d
                            WHERE d.tramite_id = documento_solicitado.tramite_id
                              AND d.tipo_documento_id = documento_solicitado.tipo_documento_id
                              AND d.subido_en >= documento_solicitado.pedido_en));
