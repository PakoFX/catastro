-- MIG-13 (#451): el Administrador administra de verdad (ADR-0011, reemplaza al ADR-0010).
-- Ve trámites, casos y predios, y asigna o reasigna casos con motivo. El control ya no es prohibírselo:
-- cada asignación queda en tramites.caso_movimiento y en la bitácora (aud_caso_movimiento, 0052).
-- Sigue sin firmar, autorizar, cobrar, validar identidades ni proponer valores. Al Director no se le quita nada.

-- 1. Separación de funciones: al ADM ya no se le niegan tramite:ver ni caso:reasignar.
CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite:solicitar|cedula|movimiento|controversia|pago|recibo|cobro|identidad|valor):'
        ELSE p_permiso ~ '^(usuario|catalogo|trabajo):administrar:'
          OR CASE p_base
                WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|valor:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver|caso:reasignar):'
                WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|valor:proponer|movimiento:abrir|predio:trazar|ot:abrir|cedula:editar):'
                ELSE false END
        END
$$;

-- 2. Permisos del rol ADM de sistema (los roles creados a partir de ADM los reciben si el Administrador los elige).
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, p.permiso
  FROM seguridad.rol r
 CROSS JOIN (VALUES ('tramite:ver:todos'), ('caso:reasignar:todos')) AS p (permiso)
 WHERE r.clave = 'ADM'
ON CONFLICT DO NOTHING;

-- 3. Lectura (RLS). Solo SELECT: el ADM no escribe en trámites; la asignación pasa por reasignar_caso.
ALTER POLICY tramite_ver ON tramites.tramite
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR', 'ADM') OR solicitante_id = seguridad.usuario_actual());
ALTER POLICY predio_personal ON cartografia.predio
    USING ((SELECT seguridad.rol_actual()) IN ('GES', 'DIR', 'ADM'));
ALTER POLICY caso_movimiento_ver ON tramites.caso_movimiento
    USING (seguridad.rol_actual() IN ('GES', 'DIR', 'ADM'));
ALTER POLICY captura_ver ON tramites.captura_cedula
    USING (seguridad.rol_actual() IN ('GES', 'DIR', 'ADM'));
ALTER POLICY documento_revision_ver ON tramites.documento_revision
    USING (seguridad.rol_actual() IN ('GES', 'DIR', 'ADM')
           AND EXISTS (SELECT 1 FROM tramites.documento d WHERE d.documento_id = documento_revision.documento_id));

-- 4. Asignar y reasignar: el Director o el Administrador, con motivo (MotivoCaso en la API).
CREATE OR REPLACE FUNCTION tramites.reasignar_caso(p_tramite bigint, p_gestor bigint, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    t record;
BEGIN
    IF coalesce(seguridad.rol_actual(), '') NOT IN ('DIR', 'ADM') THEN
        RETURN 'prohibido';
    END IF;
    SELECT tramite_id, estado, asignado_a, solicitante_id INTO t FROM tramites.tramite WHERE tramite_id = p_tramite FOR UPDATE;
    IF t.tramite_id IS NULL OR t.estado IN ('emitido', 'rechazado', 'vencido', 'cancelado') THEN
        RETURN 'cerrado';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                    WHERE u.usuario_id = p_gestor AND r.base = 'GES' AND u.estado = 'verificada') THEN
        RETURN 'gestor';
    END IF;
    IF p_gestor = t.solicitante_id THEN
        RETURN 'propio';
    END IF;
    IF p_gestor = t.asignado_a THEN
        RETURN 'mismo';
    END IF;
    UPDATE tramites.tramite SET asignado_a = p_gestor, asignado_en = now() WHERE tramite_id = p_tramite;
    INSERT INTO tramites.caso_movimiento (tramite_id, tipo, de, a, por, motivo)
    VALUES (p_tramite, 'reasignar', t.asignado_a, p_gestor, seguridad.usuario_actual(), trim(p_motivo));
    RETURN 'ok';
END $$;

CREATE OR REPLACE FUNCTION tramites.gestores_activos()
RETURNS TABLE (usuario_id bigint, nombre text, abiertos int)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT u.usuario_id,
           coalesce(nullif(concat_ws(' ', p.nombres, p.apellido_paterno, p.apellido_materno), ''), u.correo::text),
           tramites.casos_abiertos(u.usuario_id)
      FROM seguridad.usuario u
      JOIN seguridad.rol r USING (rol_id)
      LEFT JOIN padron.persona p ON p.persona_id = u.persona_id
     WHERE r.base = 'GES' AND u.estado = 'verificada' AND seguridad.rol_actual() IN ('DIR', 'ADM')
     ORDER BY 3, 2
$$;
