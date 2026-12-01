-- =====================================================================
-- 0033 · Solo recibos del predial (RF-RET-01)
-- Se retiran los recibos de luz y agua (RF-41, RF-42). Los contratos y
-- recibos que ya existían se conservan como historial, sin escritura ni
-- pantalla; el predial sigue saliendo de padron.v_recibos_predio.
-- =====================================================================

DELETE FROM seguridad.rol_permiso WHERE permiso IN ('recibo:subir:propios', 'recibo:capturar:todos');
DELETE FROM seguridad.permiso WHERE permiso IN ('recibo:subir:propios', 'recibo:capturar:todos');

UPDATE catalogo.proveedor_servicio SET activo = false WHERE clave IN ('CFE', 'CMAS');

REVOKE INSERT, UPDATE, DELETE ON padron.contrato_servicio, padron.recibo_servicio, auditoria.lote_carga FROM catastro_app;
