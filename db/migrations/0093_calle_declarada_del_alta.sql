-- #506: en la solicitud del alta, la calle sale del catálogo del mapa (o queda como referencia en domicilio_declarado)
-- y se guardan las dos calles entre las que está el terreno. Lo declarado no sustituye a tramo_frente_id, que se
-- asigna al activar el predio con su trazo: el Gestor ve si coinciden.
ALTER TABLE cartografia.predio
    ADD COLUMN calle_declarada_id bigint REFERENCES cartografia.calle,
    ADD COLUMN entre_calles_declaradas bigint[] CHECK (cardinality(entre_calles_declaradas) <= 2);
