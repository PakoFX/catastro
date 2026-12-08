-- Conserva la composición del saldo al crear la orden. Las órdenes previas no tienen ese dato.
ALTER TABLE pagos.orden_pago_concepto
    ADD COLUMN predial_importe_base numeric(12,2),
    ADD COLUMN predial_recargos numeric(12,2),
    ADD COLUMN predial_descuentos numeric(12,2),
    ADD COLUMN predial_abonos_anteriores numeric(12,2),
    ADD CONSTRAINT desglose_predial_coincide_con_saldo CHECK (
        num_nonnulls(predial_importe_base, predial_recargos, predial_descuentos, predial_abonos_anteriores) = 0
        OR (historial_id IS NOT NULL
            AND num_nonnulls(predial_importe_base, predial_recargos, predial_descuentos, predial_abonos_anteriores) = 4
            AND predial_importe_base + predial_recargos - predial_descuentos - predial_abonos_anteriores = monto)
    );
