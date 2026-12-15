-- #986 (RF-DOC-01, RF-DOC-04, RF-DOC-08): la INE y la CURP ya se entregan y se validan al crear la cuenta (RF-CTA-01,
-- RF-CTA-16), y sin identidad validada no se tramita. Ningún trámite la vuelve a pedir: el catálogo la marca como dato
-- que el sistema ya tiene (igual que el recibo predial, 0074), así que no puede ser requisito ni la pide el Gestor.
-- «Mi identidad» no cambia. Los trámites ya creados conservan sus requisitos (tramites.requisito_del_tramite) y archivos.
--
-- Si se revierte: UPDATE con consulta_sistema = false y volver a insertar sus renglones, uno por tipo de trámite
-- (cedula, no_adeudo, alta, cambio_propietario, fusion, subdivision y baja) con tipo_persona 'fisica' y obligatorio.
UPDATE catalogo.tipo_documento SET consulta_sistema = true WHERE clave = 'INE';
DELETE FROM catalogo.requisito_tramite r
 USING catalogo.tipo_documento d
 WHERE d.tipo_documento_id = r.tipo_documento_id AND d.clave = 'INE';
