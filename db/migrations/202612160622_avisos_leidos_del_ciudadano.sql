-- #1117: la campana del ciudadano guardaba lo leído en el navegador (localStorage, llave folio + estado): en otro
-- navegador o en el teléfono todo volvía a salir sin leer. Ahora usa la misma tabla que el personal. Su aviso depende
-- del estado del trámite (observaciones, por pagar, emitido…), así que se guarda en qué estado lo leyó: si el trámite
-- cambia de estado, es un aviso nuevo y vuelve a contar.
--
-- «Marcar como no leída» no borra el renglón (catastro_app no tiene DELETE): pone leido_en en -infinity y estado en
-- NULL, y así ningún aviso cuenta como leído.
--
-- Si se revierte: ALTER TABLE tramites.aviso_leido DROP COLUMN estado. La campana del personal no cambia.
ALTER TABLE tramites.aviso_leido ADD COLUMN estado catalogo.estado_tramite;
