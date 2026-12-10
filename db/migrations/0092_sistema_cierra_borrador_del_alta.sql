-- #490 (RF-MOV-08): si el alta no paga la diferencia en 15 días hábiles, el trabajo vencer_diferencia la vence y cierra
-- su borrador como baja, igual que cuando el Director la rechaza. El sistema no escribía predios; esta política solo
-- le deja pasar un predio de «en_tramite» a «baja».
CREATE POLICY predio_sistema_cierra_borrador ON cartografia.predio FOR UPDATE
    USING (coalesce(seguridad.rol_actual(), '') = '' AND current_setting('app.sistema', true) = 'si' AND estado = 'en_tramite')
    WITH CHECK (coalesce(seguridad.rol_actual(), '') = '' AND current_setting('app.sistema', true) = 'si' AND estado = 'baja');
