-- RF-TRA-05..09: folios de la cédula (CED-AAAA-nnnnnn) y de la constancia de no adeudo
-- (NAD-AAAA-nnnnnn), formato del prototipo. La sustitución y la vigencia ya las
-- cuidan los triggers y CHECK de 0001/0003.
CREATE SEQUENCE tramites.folio_cedula_seq;
CREATE SEQUENCE tramites.folio_no_adeudo_seq;
GRANT USAGE ON SEQUENCE tramites.folio_cedula_seq, tramites.folio_no_adeudo_seq TO catastro_app;
