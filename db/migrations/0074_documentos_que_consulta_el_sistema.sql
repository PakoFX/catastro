-- DIO-13 (RF-DOC-01, RF-DOC-04): el catálogo marca los documentos que el sistema consulta por su cuenta y no se le
-- piden a nadie. Hoy, el recibo predial: lo pagado y lo que se debe ya está en padron.historial_predial. La 0061 lo
-- quitó de la cédula y la constancia, pero el Gestor todavía podía pedirlo y el Administrador volver a exigirlo.
-- El tipo se queda: los expedientes viejos conservan su archivo, y lo que un Gestor ya había pedido se puede entregar.
ALTER TABLE catalogo.tipo_documento ADD COLUMN consulta_sistema boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN catalogo.tipo_documento.consulta_sistema IS
    'El sistema ya tiene el dato: no es requisito de ningún trámite ni lo pide el Gestor. Solo cambia por migración.';
UPDATE catalogo.tipo_documento SET consulta_sistema = true WHERE clave = 'PREDIAL';
DELETE FROM catalogo.requisito_tramite
 WHERE tipo_documento_id IN (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE consulta_sistema);
