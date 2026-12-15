-- #989 (RF-DOC-01, RF-MOR-04, RF-MOR-05): el instrumento público o carta poder notariada solo lo lleva la persona moral
-- o notaría. Desde #959 una persona física no tramita sobre predios de otra persona, así que nunca le aplica.
-- Cuenta quien tramita, no el titular del predio: una notaría lo sigue entregando por el predio de una persona física
-- (lo resuelven el expediente y «Pedir documento»).
-- Los trámites ya creados conservan sus requisitos (tramites.requisito_del_tramite) y sus archivos.
--
-- Si se revierte: UPDATE del mismo renglón con tipo_persona = NULL.
UPDATE catalogo.requisito_tramite r
   SET tipo_persona = 'moral'
  FROM catalogo.tipo_documento d
 WHERE d.tipo_documento_id = r.tipo_documento_id AND d.clave = 'CARTA_PODER';
