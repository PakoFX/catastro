-- =====================================================================
-- 0024 · Recibos por vivienda (RF-40..42, ERS §13)
-- Las tablas vienen de 0003; aquí van los proveedores, los permisos y los
-- grants que faltaban. Quién ve qué lo decide el RLS de cartografia.predio:
-- todo acceso a contratos y recibos pasa primero por el predio.
-- =====================================================================

INSERT INTO catalogo.proveedor_servicio (clave, nombre, servicio, unidad, formato_cuenta) VALUES
    ('CFE',  'Comisión Federal de Electricidad',            'luz',  'kWh', '^[0-9]{12}$'),
    ('CMAS', 'Comisión Municipal de Agua y Saneamiento',    'agua', 'm³',  '^[0-9]{2}-[0-9]{3}-[0-9]{4}$');

INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('recibo:subir:propios',   'Vincular servicios y subir recibos de predios propios'),
    ('recibo:capturar:todos',  'Capturar recibos y cargar archivos de convenio');

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES ('CIU', 'recibo:subir:propios'), ('VEN', 'recibo:capturar:todos')) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave;

GRANT SELECT, INSERT ON auditoria.lote_carga TO catastro_app;


-- La vista expone el id del recibo (para descargar su PDF). NULL en el predial.
CREATE OR REPLACE VIEW padron.v_recibos_predio WITH (security_invoker = true) AS
SELECT p.predio_id, ps.servicio, ps.nombre AS proveedor, c.numero_cuenta,
       r.periodo, r.fecha_emision, r.fecha_limite, r.consumo, ps.unidad,
       r.importe, r.estado::text AS estado, r.pagado_en, r.origen::text AS origen,
       r.archivo_key, r.recibo_servicio_id
FROM padron.recibo_servicio r
JOIN padron.contrato_servicio c   ON c.contrato_id = r.contrato_id
JOIN catalogo.proveedor_servicio ps ON ps.proveedor_id = c.proveedor_id
JOIN cartografia.predio p         ON p.predio_id = c.predio_id
UNION ALL
SELECT h.predio_id, 'predial'::catalogo.tipo_servicio, 'Tesorería municipal', p.clave_catastral,
       daterange(make_date(h.ejercicio, h.periodo * 2 - 1, 1),
                 (make_date(h.ejercicio, h.periodo * 2 - 1, 1) + interval '2 months')::date),
       make_date(h.ejercicio, h.periodo * 2 - 1, 1),
       (make_date(h.ejercicio, h.periodo * 2 - 1, 1) + interval '2 months' - interval '1 day')::date,
       NULL, NULL,
       h.importe_base + h.recargos - h.descuentos,
       CASE WHEN h.saldo <= 0 THEN 'pagado' ELSE 'pendiente' END,
       h.fecha_pago, 'padron_predial', NULL, NULL::bigint
FROM padron.historial_predial h
JOIN cartografia.predio p ON p.predio_id = h.predio_id;
