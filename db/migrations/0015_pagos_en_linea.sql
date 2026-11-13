-- RF-PAG-01..05: órdenes y cargos ligados al trámite. Ve el pago quien ve el
-- trámite; crea órdenes y cargos el solicitante (o el sistema); el sistema
-- (webhook/worker, rol '') y caja los actualizan.
ALTER TABLE pagos.orden_pago ENABLE ROW LEVEL SECURITY;
ALTER TABLE pagos.orden_pago_concepto ENABLE ROW LEVEL SECURITY;
ALTER TABLE pagos.pago ENABLE ROW LEVEL SECURITY;

CREATE POLICY orden_ver ON pagos.orden_pago FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = orden_pago.tramite_id));
CREATE POLICY orden_alta ON pagos.orden_pago FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t
                         WHERE t.tramite_id = orden_pago.tramite_id
                           AND (coalesce(seguridad.rol_actual(), '') = ''
                                OR t.solicitante_id = seguridad.usuario_actual())));
-- El solicitante bloquea su orden (SELECT … FOR UPDATE pasa por esta política) y solo
-- puede dejarla «expirada» para pedir otra; pagarla o cancelarla es del sistema y de caja.
CREATE POLICY orden_cambio ON pagos.orden_pago FOR UPDATE
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'CAJ')
           OR EXISTS (SELECT 1 FROM tramites.tramite t
                       WHERE t.tramite_id = orden_pago.tramite_id
                         AND t.solicitante_id = seguridad.usuario_actual()))
    WITH CHECK (coalesce(seguridad.rol_actual(), '') IN ('', 'CAJ') OR estado = 'expirada');

CREATE POLICY concepto_ver ON pagos.orden_pago_concepto FOR SELECT
    USING (EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.orden_pago_id = orden_pago_concepto.orden_pago_id));
CREATE POLICY concepto_alta ON pagos.orden_pago_concepto FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.orden_pago_id = orden_pago_concepto.orden_pago_id));

CREATE POLICY pago_ver ON pagos.pago FOR SELECT
    USING (EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.orden_pago_id = pago.orden_pago_id));
CREATE POLICY pago_alta ON pagos.pago FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM pagos.orden_pago o WHERE o.orden_pago_id = pago.orden_pago_id));
CREATE POLICY pago_cambio ON pagos.pago FOR UPDATE
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'CAJ'));

CREATE TRIGGER aud_orden_pago AFTER INSERT OR UPDATE ON pagos.orden_pago
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('orden_pago_id');
