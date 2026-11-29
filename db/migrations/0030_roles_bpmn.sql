-- =====================================================================
-- 0030 · Roles de los BPMN (ERS §14.1, ADR-0006, RF-ROL-01 y RF-ROL-02)
--
-- VEN y EDI se unen en GES; NOT y las cuentas CIU de persona moral pasan a
-- MOR; AUT es nuevo; ANA desaparece (sus cuentas quedan bloqueadas).
-- Los roles creados por el administrador cambian de base igual.
-- =====================================================================

ALTER TABLE seguridad.rol
    DROP CONSTRAINT rol_base_valida,
    DROP CONSTRAINT rol_base_coherente;

-- Un rol creado que ya usara una clave nueva se renombra a la primera libre (XAA, XAB…).
DO $$
DECLARE
    r record;
    libre char(3);
BEGIN
    FOR r IN SELECT rol_id FROM seguridad.rol WHERE clave IN ('GES', 'AUT', 'MOR') LOOP
        SELECT 'X' || chr(a) || chr(b) INTO libre
          FROM generate_series(65, 90) a, generate_series(65, 90) b
         WHERE NOT EXISTS (SELECT 1 FROM seguridad.rol x WHERE x.clave = 'X' || chr(a) || chr(b))
         ORDER BY a, b LIMIT 1;
        UPDATE seguridad.rol SET clave = libre WHERE rol_id = r.rol_id;
    END LOOP;
END $$;

-- Quienes cambian de rol vuelven a entrar.
UPDATE seguridad.sesion s SET revocada_en = now()
  FROM seguridad.usuario u
  JOIN seguridad.rol r USING (rol_id)
  JOIN padron.persona p ON p.persona_id = u.persona_id
 WHERE s.usuario_id = u.usuario_id AND s.revocada_en IS NULL
   AND (r.base IN ('VEN', 'EDI', 'NOT', 'ANA') OR (r.base = 'CIU' AND p.tipo_persona = 'moral'));

-- ANA: cuentas bloqueadas y con el rol de menos alcance, por si alguien las desbloquea sin cambiarles el rol.
UPDATE seguridad.usuario
   SET estado = CASE WHEN estado = 'baja' THEN estado ELSE 'bloqueada' END,
       rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'CIU')
 WHERE rol_id IN (SELECT rol_id FROM seguridad.rol WHERE base = 'ANA');
DELETE FROM seguridad.rol_permiso WHERE rol_id IN (SELECT rol_id FROM seguridad.rol WHERE base = 'ANA');
DELETE FROM seguridad.rol WHERE base = 'ANA';

-- EDI se une a VEN y el resultado es GES.
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT v.rol_id, rp.permiso
  FROM seguridad.rol v, seguridad.rol e JOIN seguridad.rol_permiso rp USING (rol_id)
 WHERE v.clave = 'VEN' AND e.clave = 'EDI'
ON CONFLICT DO NOTHING;
UPDATE seguridad.usuario SET rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'VEN')
 WHERE rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'EDI');
DELETE FROM seguridad.rol_permiso WHERE rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'EDI');
DELETE FROM seguridad.rol WHERE clave = 'EDI';
UPDATE seguridad.rol SET clave = 'GES', base = 'GES', nombre = 'Gestor de casos',
       descripcion = 'Atiende casos, revisa documentos y traza con orden de trabajo'
 WHERE clave = 'VEN';
UPDATE seguridad.rol SET base = 'GES' WHERE base IN ('VEN', 'EDI');

-- NOT pasa a MOR: lo de la notaría y lo del ciudadano.
UPDATE seguridad.rol SET clave = 'MOR', base = 'MOR', nombre = 'Persona moral o notaría',
       descripcion = 'Predios de la persona moral o de los instrumentos de la notaría'
 WHERE clave = 'NOT';
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT m.rol_id, rp.permiso
  FROM seguridad.rol m, seguridad.rol c JOIN seguridad.rol_permiso rp USING (rol_id)
 WHERE m.clave = 'MOR' AND c.clave = 'CIU'
ON CONFLICT DO NOTHING;
-- Las cuentas recién bloqueadas de ANA no entran aquí: son de persona física.
UPDATE seguridad.usuario u SET rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'MOR')
  FROM padron.persona p
 WHERE p.persona_id = u.persona_id AND p.tipo_persona = 'moral'
   AND u.rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'CIU');
UPDATE seguridad.rol SET descripcion = 'Persona física' WHERE clave = 'CIU';

INSERT INTO seguridad.rol (clave, base, nombre, descripcion) VALUES
    ('AUT', 'AUT', 'Autorizador', 'Autoriza planos, altas y precios');

ALTER TABLE seguridad.rol
    ADD CONSTRAINT rol_base_valida CHECK (base IN ('CIU','MOR','GES','AUT','DIR','CAJ','ADM')),
    ADD CONSTRAINT rol_base_coherente CHECK (
        CASE WHEN clave IN ('CIU','MOR','GES','AUT','DIR','CAJ','ADM') THEN base = clave
             ELSE base NOT IN ('CIU','MOR') END);

-- ---------------------------------------------------------------------
-- Permisos
-- ---------------------------------------------------------------------
INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('movimiento:autorizar:alta', 'Autorizar el plano y el alta de un predio');
UPDATE seguridad.permiso
   SET descripcion = 'Autorizar baja, fusión, subdivisión, cambio de propietario y cambio de zona'
 WHERE permiso = 'movimiento:autorizar:todos';

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES ('predio:ver:todos'), ('tramite:ver:todos'), ('movimiento:autorizar:alta'), ('estadistica:ver:todos')) AS v(permiso)
  JOIN seguridad.rol r ON r.clave = 'AUT';

-- RF-ROL-02: lo que una base nunca recibe, aunque el administrador lo intente.
-- Las mismas reglas están en ReglasAdministracion (Catastro.Core).
CREATE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:conciliar|recibo:cancelar|movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'CAJ' THEN p_permiso ~ '^(movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'AUT' THEN p_permiso ~ '^(movimiento:autorizar:todos$|cedula:firmar:|controversia:resolver:|pago:conciliar:|recibo:cancelar:)'
        WHEN 'DIR' THEN p_permiso ~ '^(movimiento:autorizar:alta$|pago:conciliar:|recibo:cancelar:)'
        ELSE false END
$$;

CREATE OR REPLACE FUNCTION seguridad.fn_adm_sin_tramites() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_base char(3);
BEGIN
    SELECT base INTO v_base FROM seguridad.rol WHERE rol_id = NEW.rol_id;
    IF seguridad.fn_permiso_prohibido(v_base, NEW.permiso) THEN
        RAISE EXCEPTION 'separación de funciones: % no recibe el permiso %', v_base, NEW.permiso;
    END IF;
    RETURN NEW;
END $$;

DELETE FROM seguridad.rol_permiso rp USING seguridad.rol r
 WHERE r.rol_id = rp.rol_id AND seguridad.fn_permiso_prohibido(r.base, rp.permiso);

-- Quién queda como autorizador también lo revisa la base: AUT en el alta, DIR en lo demás.
CREATE FUNCTION tramites.fn_validar_autorizador() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_usuario bigint := CASE TG_TABLE_NAME WHEN 'tramite' THEN (to_jsonb(NEW) ->> 'autorizado_por')::bigint
                                           ELSE (to_jsonb(NEW) ->> 'autorizada_por')::bigint END;
    v_tipo text;
    v_base char(3);
BEGIN
    SELECT t.tipo::text INTO v_tipo FROM tramites.tramite t WHERE t.tramite_id = NEW.tramite_id;
    SELECT r.base INTO v_base FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = v_usuario;
    IF v_base IS DISTINCT FROM (CASE v_tipo WHEN 'alta' THEN 'AUT' ELSE 'DIR' END) THEN
        RAISE EXCEPTION 'separación de funciones: % no autoriza un trámite de %', v_base, v_tipo USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER validar_autorizador BEFORE UPDATE OF autorizado_por ON tramites.tramite
    FOR EACH ROW WHEN (NEW.autorizado_por IS NOT NULL AND NEW.autorizado_por IS DISTINCT FROM OLD.autorizado_por)
    EXECUTE FUNCTION tramites.fn_validar_autorizador();
CREATE TRIGGER validar_autorizador BEFORE UPDATE OF autorizada_por ON tramites.orden_trabajo
    FOR EACH ROW WHEN (NEW.autorizada_por IS NOT NULL AND NEW.autorizada_por IS DISTINCT FROM OLD.autorizada_por)
    EXECUTE FUNCTION tramites.fn_validar_autorizador();

-- ---------------------------------------------------------------------
-- Row-Level Security
-- ---------------------------------------------------------------------
ALTER POLICY predio_personal ON cartografia.predio
    USING (seguridad.rol_actual() IN ('GES', 'AUT', 'DIR'));

ALTER POLICY predio_ciudadano ON cartografia.predio
    USING (seguridad.rol_actual() IN ('CIU', 'MOR') AND EXISTS (
        SELECT 1 FROM padron.propietario_predio pp
         WHERE pp.predio_id = predio.predio_id
           AND pp.persona_id = seguridad.persona_actual()
           AND upper_inf(pp.vigencia)));

ALTER POLICY predio_ciudadano_vinculado ON cartografia.predio
    USING (seguridad.rol_actual() IN ('CIU', 'MOR') AND EXISTS (
        SELECT 1 FROM padron.predio_vinculado v
         WHERE v.predio_id = predio.predio_id AND v.persona_id = seguridad.persona_actual()));

ALTER POLICY predio_notaria ON cartografia.predio
    USING (seguridad.rol_actual() = 'MOR' AND EXISTS (
        SELECT 1 FROM padron.instrumento_predio ip
          JOIN padron.instrumento_publico i USING (instrumento_id)
          JOIN seguridad.usuario u ON u.notaria_id = i.notaria_id
         WHERE ip.predio_id = predio.predio_id
           AND u.usuario_id = nullif(current_setting('app.usuario_id', true), '')::bigint));

ALTER POLICY predio_escritura ON cartografia.predio
    USING (seguridad.rol_actual() IN ('GES', 'DIR'))
    WITH CHECK (seguridad.rol_actual() IN ('GES', 'DIR'));

-- AUT solo activa el predio de un alta.
CREATE POLICY predio_autorizador ON cartografia.predio FOR UPDATE
    USING (seguridad.rol_actual() = 'AUT' AND estado = 'en_tramite')
    WITH CHECK (seguridad.rol_actual() = 'AUT' AND estado IN ('en_tramite', 'activo'));

ALTER POLICY predio_alta_ciudadano ON cartografia.predio
    WITH CHECK (seguridad.rol_actual() IN ('CIU', 'MOR') AND estado = 'en_tramite' AND geom IS NULL
                AND solicitado_por = seguridad.usuario_actual());

ALTER POLICY tramite_ver ON tramites.tramite
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR', 'CAJ')
           OR (seguridad.rol_actual() = 'AUT' AND tipo = 'alta')
           OR solicitante_id = seguridad.usuario_actual());

ALTER POLICY tramite_alta ON tramites.tramite
    WITH CHECK (seguridad.rol_actual() IN ('CIU', 'MOR', 'GES')
                AND solicitante_id = seguridad.usuario_actual());

ALTER POLICY tramite_cambio ON tramites.tramite
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR')
           OR (seguridad.rol_actual() = 'AUT' AND tipo = 'alta')
           OR solicitante_id = seguridad.usuario_actual());

ALTER POLICY documento_cambio ON tramites.documento
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES'));
