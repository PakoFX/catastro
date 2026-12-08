-- pg_restore no podía volver a crear este disparador: restaura con search_path vacío y la condición
-- `OLD.geom IS DISTINCT FROM NEW.geom` no encuentra el `=` de PostGIS («operator is not unique»), así que
-- ningún respaldo de pg_dump se restauraba completo. Comparar los bytes de la geometría da lo mismo (cambio
-- exacto) y el cast a bytea se resuelve por tipo, sin depender del search_path.
DROP TRIGGER IF EXISTS tramo_piezas_3d_au ON cartografia.tramo_calle;
CREATE TRIGGER tramo_piezas_3d_au AFTER UPDATE OF geom ON cartografia.tramo_calle
    FOR EACH ROW WHEN (OLD.geom::bytea IS DISTINCT FROM NEW.geom::bytea)
    EXECUTE FUNCTION cartografia.fn_tramo_piezas_3d();
