-- RF-PAG-10: el titular del padrón identifica el expediente de ventanilla.
ALTER TABLE tramites.tramite ALTER COLUMN solicitante_id DROP NOT NULL;

INSERT INTO seguridad.permiso (permiso, descripcion)
VALUES ('pago:referencia:todos', 'Generar referencias de pago para expedientes sin cuenta');

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'pago:referencia:todos' FROM seguridad.rol WHERE clave = 'GES';

ALTER POLICY orden_alta ON pagos.orden_pago
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t
                         WHERE t.tramite_id = orden_pago.tramite_id
                           AND (coalesce(seguridad.rol_actual(), '') = ''
                                OR (seguridad.rol_actual() = 'GES' AND orden_pago.estado = 'por_autorizar')
                                OR (orden_pago.estado = 'pendiente' AND t.solicitante_id = seguridad.usuario_actual())
                                OR (orden_pago.estado = 'pendiente' AND seguridad.rol_actual() = 'GES'
                                    AND t.solicitante_id IS NULL AND t.asignado_a = seguridad.usuario_actual()))));
