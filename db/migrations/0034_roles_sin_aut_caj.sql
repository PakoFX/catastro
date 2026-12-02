-- =====================================================================
-- 0034 · Tres roles de personal: GES, DIR y ADM (ERS §14.1, ADR-0007)
--
-- Se retiran AUT y CAJ. Lo que autorizaba AUT pasa a DIR. Sin caja: todo
-- pago lo confirma Openpay. GES propone resolver una discrepancia o cancelar
-- un recibo y DIR, que debe ser otra persona, decide.
-- Las cuentas AUT y CAJ quedan bloqueadas; el administrador les da otro rol.
-- =====================================================================

UPDATE seguridad.sesion s SET revocada_en = now()
  FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
 WHERE s.usuario_id = u.usuario_id AND s.revocada_en IS NULL AND r.base IN ('AUT', 'CAJ');

-- Bloqueadas y con el rol de menos alcance, por si alguien las desbloquea sin cambiarles el rol.
UPDATE seguridad.usuario
   SET estado = CASE WHEN estado = 'baja' THEN estado ELSE 'bloqueada' END,
       rol_id = (SELECT rol_id FROM seguridad.rol WHERE clave = 'CIU')
 WHERE rol_id IN (SELECT rol_id FROM seguridad.rol WHERE base IN ('AUT', 'CAJ'));
DELETE FROM seguridad.rol_permiso WHERE rol_id IN (SELECT rol_id FROM seguridad.rol WHERE base IN ('AUT', 'CAJ'));
DELETE FROM seguridad.rol WHERE base IN ('AUT', 'CAJ');

ALTER TABLE seguridad.rol
    DROP CONSTRAINT rol_base_valida,
    DROP CONSTRAINT rol_base_coherente,
    ADD CONSTRAINT rol_base_valida CHECK (base IN ('CIU','MOR','GES','DIR','ADM')),
    ADD CONSTRAINT rol_base_coherente CHECK (
        CASE WHEN clave IN ('CIU','MOR','GES','DIR','ADM') THEN base = clave
             ELSE base NOT IN ('CIU','MOR') END);

-- ---------------------------------------------------------------------
-- Permisos. Espejo de ReglasAdministracion (Catastro.Core).
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|predio:trazar|ot:abrir|cedula:editar):'
        ELSE false END
$$;

INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('pago:resolver:todos',            'Decidir una discrepancia de pago'),
    ('pago:proponer:todos',            'Proponer cómo resolver una discrepancia de pago'),
    ('recibo:pedir_cancelacion:todos', 'Pedir que se cancele un recibo oficial');
UPDATE seguridad.permiso SET descripcion = 'Revisar pagos contra Openpay y proponer soluciones' WHERE permiso = 'pago:conciliar:todos';
UPDATE seguridad.permiso SET descripcion = 'Autorizar la cancelación de un recibo oficial' WHERE permiso = 'recibo:cancelar:todos';

DELETE FROM seguridad.rol_permiso rp USING seguridad.rol r
 WHERE r.rol_id = rp.rol_id AND seguridad.fn_permiso_prohibido(r.base, rp.permiso);

INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT r.rol_id, v.permiso
  FROM (VALUES
    ('GES', 'pago:conciliar:todos'), ('GES', 'pago:proponer:todos'), ('GES', 'recibo:pedir_cancelacion:todos'),
    ('DIR', 'pago:conciliar:todos'), ('DIR', 'pago:resolver:todos'), ('DIR', 'recibo:cancelar:todos'),
    ('DIR', 'movimiento:autorizar:alta')) AS v(clave, permiso)
  JOIN seguridad.rol r ON r.clave = v.clave
ON CONFLICT DO NOTHING;

CREATE OR REPLACE FUNCTION tramites.fn_validar_autorizador() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_usuario bigint := CASE TG_TABLE_NAME WHEN 'tramite' THEN (to_jsonb(NEW) ->> 'autorizado_por')::bigint
                                           ELSE (to_jsonb(NEW) ->> 'autorizada_por')::bigint END;
    v_base char(3);
BEGIN
    SELECT r.base INTO v_base FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = v_usuario;
    IF v_base IS DISTINCT FROM 'DIR' THEN
        RAISE EXCEPTION 'separación de funciones: % no autoriza trámites', v_base USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;

-- ---------------------------------------------------------------------
-- Discrepancias y cancelaciones: alguien propone y otra persona decide
-- ---------------------------------------------------------------------
ALTER TABLE pagos.pago
    ADD COLUMN propuesta     text,
    ADD COLUMN propuesta_por bigint REFERENCES seguridad.usuario,
    ADD COLUMN propuesta_en  timestamptz,
    ADD CONSTRAINT propuesta_completa CHECK ((propuesta IS NULL) = (propuesta_por IS NULL) AND (propuesta IS NULL) = (propuesta_en IS NULL)),
    ADD CONSTRAINT resuelve_otra_persona CHECK (propuesta_por IS NULL OR resuelto_por IS NULL OR resuelto_por <> propuesta_por);

ALTER TABLE pagos.recibo_oficial
    ADD COLUMN cancelacion_motivo     text,
    ADD COLUMN cancelacion_pedida_por bigint REFERENCES seguridad.usuario,
    ADD COLUMN cancelacion_pedida_en  timestamptz,
    ADD CONSTRAINT cancelacion_pedida_completa CHECK ((cancelacion_motivo IS NULL) = (cancelacion_pedida_por IS NULL)
        AND (cancelacion_motivo IS NULL) = (cancelacion_pedida_en IS NULL)),
    ADD CONSTRAINT cancela_otra_persona CHECK (cancelacion_pedida_por IS NULL OR cancelado_por IS NULL OR cancelado_por <> cancelacion_pedida_por);

CREATE OR REPLACE VIEW pagos.v_discrepancia WITH (security_invoker = true) AS
SELECT *
  FROM (SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text AS metodo, p.monto,
               o.monto AS monto_orden, p.completado_en,
               CASE
                   WHEN p.monto <> o.monto THEN 'El monto cobrado no coincide con la orden'
                   WHEN row_number() OVER (PARTITION BY o.orden_pago_id ORDER BY p.completado_en, p.pago_id) > 1
                       THEN 'Cobro duplicado: la orden ya estaba pagada; devolver en Openpay'
                   WHEN o.estado <> 'pagada' THEN 'Cobro sobre una orden ' || o.estado::text
                   WHEN t.estado = 'por_pagar' THEN 'Orden pagada pero el trámite no avanzó'
               END AS motivo,
               p.propuesta, p.propuesta_por
          FROM pagos.pago p
          JOIN pagos.orden_pago o USING (orden_pago_id)
          JOIN tramites.tramite t USING (tramite_id)
         WHERE p.estado = 'completed' AND p.resuelto_en IS NULL) d
 WHERE motivo IS NOT NULL;

-- Nadie marca un pago a mano: solo el sistema (webhook o consulta a Openpay) cambia estado o monto.
CREATE FUNCTION pagos.fn_pago_solo_sistema() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(seguridad.rol_actual(), '') <> ''
       AND (NEW.estado, NEW.monto, NEW.openpay_id, NEW.orden_pago_id) IS DISTINCT FROM (OLD.estado, OLD.monto, OLD.openpay_id, OLD.orden_pago_id) THEN
        RAISE EXCEPTION 'un pago solo lo confirma Openpay' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER pago_solo_sistema BEFORE UPDATE ON pagos.pago FOR EACH ROW EXECUTE FUNCTION pagos.fn_pago_solo_sistema();

-- ---------------------------------------------------------------------
-- Row-Level Security
-- ---------------------------------------------------------------------
DROP POLICY predio_autorizador ON cartografia.predio;
ALTER POLICY predio_personal ON cartografia.predio USING (seguridad.rol_actual() IN ('GES', 'DIR'));
ALTER POLICY tramite_ver ON tramites.tramite
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR') OR solicitante_id = seguridad.usuario_actual());
ALTER POLICY tramite_cambio ON tramites.tramite
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR') OR solicitante_id = seguridad.usuario_actual());
-- El personal solo expira órdenes vencidas («Conciliar ahora»); pagarlas es del sistema.
ALTER POLICY orden_cambio ON pagos.orden_pago
    USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR')
           OR EXISTS (SELECT 1 FROM tramites.tramite t
                       WHERE t.tramite_id = orden_pago.tramite_id AND t.solicitante_id = seguridad.usuario_actual()))
    WITH CHECK (coalesce(seguridad.rol_actual(), '') = '' OR estado = 'expirada');
ALTER POLICY pago_cambio ON pagos.pago USING (coalesce(seguridad.rol_actual(), '') IN ('', 'GES', 'DIR'));
