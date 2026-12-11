-- #678: dos Gestores sobre la misma identidad. La revisión que manda la pantalla solo cambiaba al subir un documento, así
-- que el segundo Gestor podía validar encima de la «Pedir corrección» del primero.
--
-- `version` sube con cada envío a revisión y con cada decisión. La revisión es la suma del último documento y de esta
-- versión: las dos solo crecen, así que cualquier cambio la mueve y una decisión vieja recibe 409.
ALTER TABLE seguridad.validacion_identidad ADD COLUMN version integer NOT NULL DEFAULT 1;
