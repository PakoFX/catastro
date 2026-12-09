-- Versión del mapa para la caché de teselas del personal (#260, ERS §10.2).
-- La API guarda en memoria las teselas de Gestor y Director (ven todos los predios: la misma tesela para
-- todos). La llave lleva la versión del mapa: cuántas transacciones confirmadas cambiaron lo que dibuja la
-- tesela. Cada una agrega su fila (txid) a cartografia.cambio_mapa; nadie actualiza una fila compartida, así
-- que no hay bloqueos entre transacciones. La versión se cuenta en la misma sentencia que arma la tesela
-- (mismo snapshot): una tesela nunca se guarda con una versión que incluya un cambio que ella no ve.
-- Las filas no se borran: son una por transacción que toca la cartografía (editor, movimientos, cargas).
CREATE TABLE cartografia.cambio_mapa (
    txid  bigint      PRIMARY KEY,
    fecha timestamptz NOT NULL DEFAULT now()
);
GRANT SELECT ON cartografia.cambio_mapa TO catastro_app;

CREATE FUNCTION cartografia.fn_cambio_mapa()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO cartografia.cambio_mapa (txid) VALUES (txid_current()) ON CONFLICT (txid) DO NOTHING;
    RETURN NULL;
END
$$;
REVOKE ALL ON FUNCTION cartografia.fn_cambio_mapa() FROM PUBLIC;

-- Por sentencia, no por fila: una carga masiva (Datagen) agrega una sola fila por transacción.
CREATE TRIGGER predio_cambio_mapa AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON cartografia.predio
    FOR EACH STATEMENT EXECUTE FUNCTION cartografia.fn_cambio_mapa();
CREATE TRIGGER construccion_cambio_mapa AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON cartografia.construccion
    FOR EACH STATEMENT EXECUTE FUNCTION cartografia.fn_cambio_mapa();
CREATE TRIGGER tramo_calle_cambio_mapa AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON cartografia.tramo_calle
    FOR EACH STATEMENT EXECUTE FUNCTION cartografia.fn_cambio_mapa();
CREATE TRIGGER pieza_3d_cambio_mapa AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON cartografia.pieza_3d
    FOR EACH STATEMENT EXECUTE FUNCTION cartografia.fn_cambio_mapa();
