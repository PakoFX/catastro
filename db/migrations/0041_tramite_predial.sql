-- 0041 · Trámite «predial» (RF-PAG-09). Va sola: un valor nuevo de un ENUM no se puede usar en la misma
-- transacción que lo crea; lo usa la 0042.
ALTER TYPE catalogo.tipo_tramite ADD VALUE IF NOT EXISTS 'predial';
