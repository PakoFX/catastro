-- EVE-7 (RF-MOR-04, RF-MOR-05): para el predio de otra persona, la ERS pide un instrumento público o una carta poder
-- notariada, no una carta poder simple. El documento conserva su clave (CARTA_PODER, la que usa el expediente) y
-- acepta cualquiera de los dos; el Gestor rechaza, con motivo, una carta simple o sin notariar.
UPDATE catalogo.tipo_documento SET nombre = 'Instrumento público o carta poder notariada' WHERE clave = 'CARTA_PODER';
UPDATE catalogo.requisito_tramite r
   SET condicion = 'Solo si el predio es de otra persona: instrumento público o carta poder notariada'
  FROM catalogo.tipo_documento d
 WHERE d.tipo_documento_id = r.tipo_documento_id AND d.clave = 'CARTA_PODER' AND r.tipo_tramite IN ('cedula', 'no_adeudo');
