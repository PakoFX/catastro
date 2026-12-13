-- #929 (RF-ADM-01, RF-TRA-04): calendario ficticio de descanso del PERSONAL del Ayuntamiento en 2027, además de los
-- festivos oficiales de 0010. Los plazos de los trámites ya cuentan solo días hábiles; con estos días, la fecha límite
-- también salta Semana Santa y el periodo vacacional de diciembre.
--   · Semana Santa: lunes 22 a viernes 26 de marzo de 2027 (el jueves 25 y el viernes 26 ya estaban como festivos).
--   · Periodo vacacional de diciembre: lunes 20 a viernes 31 de diciembre de 2027 (el 25 cae en sábado).
-- Solo días entre semana (los sábados y domingos ya son inhábiles). Lo que ya esté, se queda con su motivo.
-- Si un trámite abierto tiene su fecha límite dentro de estos días, el disparador `recorrer_plazos` (0122) la recorre
-- al siguiente día hábil. Para revertir: DELETE FROM catalogo.dia_inhabil WHERE motivo IN ('Semana Santa (personal)',
-- 'Vacaciones de diciembre (personal)') AND fecha >= '2027-01-01' (los plazos ya recorridos no se acortan).
INSERT INTO catalogo.dia_inhabil (fecha, motivo)
SELECT d::date, 'Semana Santa (personal)'
  FROM generate_series(DATE '2027-03-22', DATE '2027-03-26', INTERVAL '1 day') AS g(d)
 WHERE extract(isodow FROM d) < 6
UNION ALL
SELECT d::date, 'Vacaciones de diciembre (personal)'
  FROM generate_series(DATE '2027-12-20', DATE '2027-12-31', INTERVAL '1 day') AS g(d)
 WHERE extract(isodow FROM d) < 6
ON CONFLICT DO NOTHING;
