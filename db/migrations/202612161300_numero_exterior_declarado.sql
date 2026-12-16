-- #1173 (RF-MOV-01): el número exterior del alta solo viajaba dentro de domicilio_declarado («Hidalgo 12 Mz 3 int. B») y el
-- predio autorizado se quedaba sin numero_postal: salía nada más con su calle. Ahora se guarda aparte y, al autorizar, pasa
-- a numero_postal. No se llena antes: con numero_postal y sin calle de frente, el trámite mostraría solo «12» como dirección.
--
-- Las altas pedidas antes solo tienen el texto y quedan igual: puede llevar manzana, lote o interior y no se adivina.
-- NULL = «Sin número» o un alta que no lo mandó aparte. Si se revierte la versión, la columna sobra y no estorba.
ALTER TABLE cartografia.predio
    ADD COLUMN numero_exterior_declarado text CHECK (numero_exterior_declarado ~ '[0-9]' AND length(numero_exterior_declarado) <= 20);
