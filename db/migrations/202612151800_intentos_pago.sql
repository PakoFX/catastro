-- Un intento puede existir antes de que Openpay le asigne un identificador.
ALTER TABLE pagos.orden_pago ADD CONSTRAINT orden_pago_id_tramite_unico UNIQUE (orden_pago_id, tramite_id);

CREATE TABLE pagos.intento_cargo (
    order_id text PRIMARY KEY,
    orden_pago_id bigint NOT NULL,
    tramite_id bigint NOT NULL,
    metodo catalogo.metodo_pago NOT NULL,
    estado text NOT NULL CHECK (estado IN ('preparado', 'enviado', 'revision', 'pendiente', 'no_enviado', 'cerrado')),
    openpay_id text UNIQUE,
    creado_en timestamptz NOT NULL DEFAULT clock_timestamp(),
    actualizado_en timestamptz NOT NULL DEFAULT clock_timestamp(),
    FOREIGN KEY (orden_pago_id, tramite_id) REFERENCES pagos.orden_pago (orden_pago_id, tramite_id),
    CHECK (estado <> 'pendiente' OR openpay_id IS NOT NULL)
);

CREATE UNIQUE INDEX intento_cargo_uno_abierto ON pagos.intento_cargo (tramite_id)
    WHERE estado IN ('preparado', 'enviado', 'revision', 'pendiente');

ALTER TABLE pagos.intento_cargo ENABLE ROW LEVEL SECURITY;
CREATE POLICY intento_cargo_ver ON pagos.intento_cargo FOR SELECT
    USING (EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.orden_pago_id = intento_cargo.orden_pago_id));
CREATE POLICY intento_cargo_escribir ON pagos.intento_cargo FOR ALL
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = intento_cargo.tramite_id
        AND (coalesce(seguridad.rol_actual(), '') = '' OR t.solicitante_id = seguridad.usuario_actual()
            OR (seguridad.rol_actual() = 'GES' AND t.solicitante_id IS NULL))))
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = intento_cargo.tramite_id
        AND (coalesce(seguridad.rol_actual(), '') = '' OR t.solicitante_id = seguridad.usuario_actual()
            OR (seguridad.rol_actual() = 'GES' AND t.solicitante_id IS NULL))));
GRANT SELECT, INSERT, UPDATE ON pagos.intento_cargo TO catastro_app;
