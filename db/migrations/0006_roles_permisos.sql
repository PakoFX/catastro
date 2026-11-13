-- =====================================================================
-- 0006 · Roles y permisos de la aplicación (ERS §4.1)
--
-- Permiso = recurso:accion:alcance. Agregar uno no cambia rutas: se
-- inserta aquí (en una migración nueva) y se asigna al rol.
-- Alcances: propios (predios vinculados), instrumento (notaría),
-- a_nombre (ventanilla a nombre de alguien), ot (con orden de trabajo
-- abierta), todos.
-- =====================================================================

INSERT INTO seguridad.rol (clave, nombre, descripcion) VALUES
    ('CIU', 'Ciudadano',      'Persona física o representante de persona moral'),
    ('NOT', 'Notaría',        'Notario o personal de notaría'),
    ('VEN', 'Ventanilla',     'Atención y revisión de expedientes'),
    ('EDI', 'Editor',         'Edición cartográfica con orden de trabajo'),
    ('DIR', 'Director',       'Autoriza, firma y resuelve controversias'),
    ('CAJ', 'Caja',           'Conciliación de pagos y recibos'),
    ('ANA', 'Analista',       'Estadísticas y exportaciones'),
    ('ADM', 'Administrador',  'Usuarios, roles, catálogos y tarifas');

INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('predio:ver:propios',           'Ver en el mapa los predios vinculados'),
    ('predio:ver:instrumento',       'Ver los predios de los instrumentos de la notaría'),
    ('predio:ver:todos',             'Ver todos los predios'),
    ('predio:vincular:propios',      'Vincular un predio por CURP/RFC y folio de recibo'),
    ('tramite:solicitar:propios',    'Solicitar cédula o no adeudo de predios propios'),
    ('tramite:solicitar:instrumento','Solicitar cédula o no adeudo de predios del instrumento'),
    ('tramite:solicitar:a_nombre',   'Solicitar un trámite a nombre de otra persona'),
    ('documento:subir:propios',      'Subir documentos a trámites propios'),
    ('documento:subir:todos',        'Subir documentos a cualquier trámite'),
    ('documento:revisar:todos',      'Revisión manual de documentos'),
    ('pago:pagar:propios',           'Pagar en línea trámites propios'),
    ('cedula:editar:todos',          'Editar la cédula antes de emitir'),
    ('cedula:firmar:todos',          'Firmar y emitir cédulas'),
    ('ot:abrir:todos',               'Abrir órdenes de trabajo'),
    ('predio:trazar:ot',             'Trazar polígonos con orden de trabajo abierta'),
    ('movimiento:autorizar:todos',   'Autorizar alta, baja, fusión, subdivisión y cambio de zona'),
    ('controversia:resolver:todos',  'Resolver controversias'),
    ('pago:conciliar:todos',         'Conciliar pagos contra Openpay'),
    ('recibo:cancelar:todos',        'Cancelar recibos con justificación'),
    ('estadistica:ver:todos',        'Ver estadísticas y exportar'),
    ('usuario:administrar:todos',    'Usuarios y roles'),
    ('catalogo:administrar:todos',   'Catálogos y tarifas'),
    ('bitacora:leer:todos',          'Consultar la bitácora');

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, p.permiso
  FROM (VALUES
    ('CIU', 'predio:ver:propios'), ('CIU', 'predio:vincular:propios'), ('CIU', 'tramite:solicitar:propios'),
    ('CIU', 'documento:subir:propios'), ('CIU', 'pago:pagar:propios'),
    ('NOT', 'predio:ver:instrumento'), ('NOT', 'tramite:solicitar:instrumento'),
    ('NOT', 'documento:subir:propios'), ('NOT', 'pago:pagar:propios'),
    ('VEN', 'predio:ver:todos'), ('VEN', 'tramite:solicitar:a_nombre'), ('VEN', 'documento:subir:todos'),
    ('VEN', 'documento:revisar:todos'), ('VEN', 'cedula:editar:todos'), ('VEN', 'ot:abrir:todos'),
    ('EDI', 'predio:ver:todos'), ('EDI', 'predio:trazar:ot'),
    ('DIR', 'predio:ver:todos'), ('DIR', 'cedula:editar:todos'), ('DIR', 'cedula:firmar:todos'),
    ('DIR', 'movimiento:autorizar:todos'), ('DIR', 'controversia:resolver:todos'),
    ('DIR', 'estadistica:ver:todos'), ('DIR', 'bitacora:leer:todos'),
    ('CAJ', 'pago:conciliar:todos'), ('CAJ', 'recibo:cancelar:todos'),
    ('ANA', 'predio:ver:todos'), ('ANA', 'estadistica:ver:todos'),
    ('ADM', 'usuario:administrar:todos'), ('ADM', 'catalogo:administrar:todos'), ('ADM', 'bitacora:leer:todos')
  ) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave
  JOIN seguridad.permiso p ON p.permiso = v.permiso;

-- §4.2: el administrador no autoriza trámites. Si alguien se lo asigna, falla.
CREATE FUNCTION seguridad.fn_adm_sin_tramites() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.permiso ~ '^(tramite|cedula|movimiento):'
       AND EXISTS (SELECT 1 FROM seguridad.rol WHERE rol_id = NEW.rol_id AND clave = 'ADM') THEN
        RAISE EXCEPTION 'separación de funciones: ADM no recibe permisos de trámites (%)', NEW.permiso;
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER adm_sin_tramites BEFORE INSERT OR UPDATE ON seguridad.rol_permiso
    FOR EACH ROW EXECUTE FUNCTION seguridad.fn_adm_sin_tramites();
