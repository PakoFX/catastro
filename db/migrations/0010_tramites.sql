-- =====================================================================
-- 0010 · Trámites: RLS, requisitos, días inhábiles y bandeja
-- RF-TRA-01/02/04, RF-DOC-01, ERS §8.1.
-- =====================================================================

-- Usuario de la transacción ('' = sistema: worker o webhook).
CREATE FUNCTION seguridad.usuario_actual() RETURNS bigint LANGUAGE sql STABLE AS
$$ SELECT nullif(current_setting('app.usuario_id', true), '')::bigint $$;

-- ---------------------------------------------------------------------
-- RLS: el solicitante ve y mueve lo suyo; el personal que atiende, todo.
-- tramite_predio y tramite_evento heredan la visibilidad del trámite.
-- ---------------------------------------------------------------------
ALTER TABLE tramites.tramite ENABLE ROW LEVEL SECURITY;
ALTER TABLE tramites.tramite_predio ENABLE ROW LEVEL SECURITY;
ALTER TABLE tramites.tramite_evento ENABLE ROW LEVEL SECURITY;

CREATE POLICY tramite_ver ON tramites.tramite FOR SELECT
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'VEN', 'DIR', 'CAJ', 'ANA')
           OR solicitante_id = seguridad.usuario_actual());

CREATE POLICY tramite_alta ON tramites.tramite FOR INSERT
    WITH CHECK (seguridad.rol_actual() IN ('CIU', 'NOT', 'VEN')
                AND solicitante_id = seguridad.usuario_actual());

CREATE POLICY tramite_cambio ON tramites.tramite FOR UPDATE
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'VEN', 'DIR')
           OR solicitante_id = seguridad.usuario_actual());

CREATE POLICY tramite_predio_ver ON tramites.tramite_predio FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = tramite_predio.tramite_id));
CREATE POLICY tramite_predio_alta ON tramites.tramite_predio FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = tramite_predio.tramite_id));

CREATE POLICY tramite_evento_ver ON tramites.tramite_evento FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = tramite_evento.tramite_id));
CREATE POLICY tramite_evento_alta ON tramites.tramite_evento FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = tramite_evento.tramite_id));

-- Bandeja (RF-TRA, Bandeja.dc.html): ventanilla y director.
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('tramite:ver:todos', 'Bandeja de trámites');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'tramite:ver:todos' FROM seguridad.rol WHERE clave IN ('VEN', 'DIR');

-- Un solo trámite abierto del mismo tipo por predio (la API responde 409 antes; esto es la red).
CREATE INDEX tramite_predio_predio_ix ON tramites.tramite_predio (predio_id);

CREATE TRIGGER aud_tramite AFTER INSERT OR UPDATE ON tramites.tramite
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('tramite_id');

-- ---------------------------------------------------------------------
-- Requisitos por trámite (RF-DOC-01). Validador NULL = solo revisión manual.
-- ---------------------------------------------------------------------
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a, requiere_ambos_lados, validador, vigencia_dias) VALUES
    ('INE',               'Identificación oficial (INE)',                  'fisica', true,  'ine',     NULL),
    ('ESCRITURA',         'Escritura o título de propiedad',               'ambas',  false, NULL,      NULL),
    ('PREDIAL',           'Último recibo de predial pagado',               'ambas',  false, 'predial', 365),
    ('ACTA_CONSTITUTIVA', 'Acta constitutiva',                             'moral',  false, NULL,      NULL),
    ('PODER',             'Poder notarial del representante legal',        'moral',  false, NULL,      NULL),
    ('CARTA_PODER',       'Carta poder simple con copia de INE de testigos','ambas', false, NULL,      NULL);

INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, condicion)
SELECT v.tipo::catalogo.tipo_tramite, d.tipo_documento_id, v.persona::catalogo.tipo_persona, v.obligatorio, v.condicion
  FROM (VALUES
    ('cedula',    'INE',               'fisica', true,  NULL),
    ('cedula',    'ESCRITURA',         NULL,     true,  NULL),
    ('cedula',    'PREDIAL',           NULL,     true,  NULL),
    ('cedula',    'ACTA_CONSTITUTIVA', 'moral',  true,  NULL),
    ('cedula',    'PODER',             'moral',  true,  NULL),
    ('cedula',    'CARTA_PODER',       NULL,     false, 'Solo si quien tramita no es el propietario'),
    ('no_adeudo', 'INE',               'fisica', true,  NULL),
    ('no_adeudo', 'PREDIAL',           NULL,     true,  NULL),
    ('no_adeudo', 'PODER',             'moral',  true,  NULL),
    ('no_adeudo', 'CARTA_PODER',       NULL,     false, 'Solo si quien tramita no es el propietario')
  ) AS v(tipo, clave, persona, obligatorio, condicion)
  JOIN catalogo.tipo_documento d ON d.clave = v.clave;

-- Días de descanso obligatorio (LFT art. 74) 2026-2027; el administrador agrega los municipales.
INSERT INTO catalogo.dia_inhabil (fecha, motivo) VALUES
    ('2026-01-01', 'Año nuevo'), ('2026-02-02', 'Día de la Constitución'), ('2026-03-16', 'Natalicio de Benito Juárez'),
    ('2026-04-02', 'Jueves santo'), ('2026-04-03', 'Viernes santo'), ('2026-05-01', 'Día del trabajo'),
    ('2026-09-16', 'Independencia'), ('2026-11-02', 'Día de muertos'), ('2026-11-16', 'Revolución mexicana'),
    ('2026-12-25', 'Navidad'),
    ('2027-01-01', 'Año nuevo'), ('2027-02-01', 'Día de la Constitución'), ('2027-03-15', 'Natalicio de Benito Juárez'),
    ('2027-03-25', 'Jueves santo'), ('2027-03-26', 'Viernes santo'), ('2027-05-01', 'Día del trabajo'),
    ('2027-09-16', 'Independencia'), ('2027-11-02', 'Día de muertos'), ('2027-11-15', 'Revolución mexicana'),
    ('2027-12-25', 'Navidad')
ON CONFLICT DO NOTHING;

-- La bandeja respeta RLS de quien consulta (sin esto la vista corre como su dueño).
ALTER VIEW tramites.v_bandeja SET (security_invoker = true);
GRANT SELECT ON tramites.v_bandeja TO catastro_app;
