-- 0035 · Estado «por autorizar» de la orden de pago (RF-COB-01). Va sola: un valor nuevo de un ENUM no se
-- puede usar en la misma transacción que lo crea; lo usa la 0036.
ALTER TYPE catalogo.estado_orden_pago ADD VALUE IF NOT EXISTS 'por_autorizar' BEFORE 'pendiente';
