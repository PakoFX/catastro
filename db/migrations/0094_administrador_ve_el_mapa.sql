-- =====================================================================
-- 0094 · El Administrador ve el mapa del personal y los recibos del predio
-- (MIG-19, #499; ADR-0011)
-- Miguel pidió (2026-12-10) que el ADM vea todo igual que el Director: el
-- mapa del personal, los recibos y la portada con el tablero. La 0086 le dio
-- tramite:ver:todos y ya incluyó al ADM en la RLS de cartografia.predio,
-- pero no el permiso predio:ver:todos. Con él ve predios, fichas, teselas y
-- el historial de recibos del predial. Solo lectura: trazar, autorizar,
-- cobrar y cancelar siguen prohibidos (fn_permiso_prohibido de la 0086).
-- =====================================================================

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, 'predio:ver:todos'
  FROM seguridad.rol r
 WHERE r.clave = 'ADM'
ON CONFLICT DO NOTHING;
