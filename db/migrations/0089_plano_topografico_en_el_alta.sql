-- DIO-15 (#471, RF-DOC-01, RF-MOV-01): el alta recibe el plano topográfico con cuadro de construcción, que el editor
-- ya sabe importar (RF-EDI-06). Es opcional: sin plano, el Gestor toma las medidas en la visita.
-- El croquis no cambia: también lo pide la fusión.
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a)
VALUES ('PLANO_TOPOGRAFICO', 'Plano topográfico con cuadro de construcción', 'ambas');

INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, condicion)
SELECT 'alta', tipo_documento_id, NULL, false,
       'Con vértices en coordenadas UTM, rumbos, distancias y colindancias. PDF, JPG o PNG. Si no lo tienes, las medidas se toman en la visita.'
  FROM catalogo.tipo_documento WHERE clave = 'PLANO_TOPOGRAFICO';
