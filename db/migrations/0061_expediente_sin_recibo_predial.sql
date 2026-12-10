-- RF-DOC-04: lo que el sistema ya tiene se consulta, no se pide. El predial de cada predio ya vive en
-- padron.historial_predial (lo pagado, lo que se debe y lo prescrito, RF-PAG-09) y la constancia revisa el
-- adeudo por su cuenta, así que la cédula y la constancia dejan de pedir el «Último recibo de predial pagado»
-- que puso la 0010. El tipo de documento se queda: los expedientes viejos conservan su archivo y el
-- Administrador puede volver a pedirlo desde Catálogos. No toca el folio del recibo que se pide al vincular un
-- predio (RF-VIN-02), que es otra cosa.
DELETE FROM catalogo.requisito_tramite
 WHERE tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = 'PREDIAL')
   AND tipo_tramite IN ('cedula', 'no_adeudo');
