-- Roles creados por el administrador (RF-ADM-01). Cada rol parte de uno de los 8 de la
-- ERS §4 (`base`): la base decide qué ve en la BD (RLS con app.rol = base) y qué pasos del
-- flujo puede dar; sus permisos se eligen aparte. Los 8 de sistema tienen base = clave.
ALTER TABLE seguridad.rol DROP CONSTRAINT rol_clave_check;
ALTER TABLE seguridad.rol ADD COLUMN base char(3);
UPDATE seguridad.rol SET base = clave;
ALTER TABLE seguridad.rol
    ALTER COLUMN base SET NOT NULL,
    ADD CONSTRAINT rol_clave_formato CHECK (clave ~ '^[A-Z]{3}$'),
    ADD CONSTRAINT rol_base_valida CHECK (base IN ('CIU','NOT','VEN','EDI','DIR','CAJ','ANA','ADM')),
    -- un rol de sistema no cambia de base; los nuevos solo parten del personal
    ADD CONSTRAINT rol_base_coherente CHECK (
        CASE WHEN clave IN ('CIU','NOT','VEN','EDI','DIR','CAJ','ANA','ADM') THEN base = clave
             ELSE base NOT IN ('CIU','NOT') END);

GRANT DELETE ON seguridad.rol TO catastro_app;
CREATE TRIGGER aud_rol AFTER INSERT OR UPDATE OR DELETE ON seguridad.rol
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('rol_id');

-- Las reglas que miraban la clave ahora miran la base.
CREATE OR REPLACE FUNCTION seguridad.fn_adm_sin_tramites() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.permiso ~ '^(tramite|cedula|movimiento):'
       AND EXISTS (SELECT 1 FROM seguridad.rol WHERE rol_id = NEW.rol_id AND base = 'ADM') THEN
        RAISE EXCEPTION 'separación de funciones: ADM no recibe permisos de trámites (%)', NEW.permiso;
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION tramites.fn_validar_firma() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_llave seguridad.llave_firma%ROWTYPE;
    v_rol   char(3);
BEGIN
    SELECT * INTO v_llave FROM seguridad.llave_firma WHERE llave_id = NEW.llave_id;
    IF NOT (v_llave.vigencia @> NEW.emitido_en) OR (v_llave.revocada_en IS NOT NULL AND v_llave.revocada_en <= NEW.emitido_en) THEN
        RAISE EXCEPTION 'La llave % no estaba vigente al firmar', v_llave.kid USING ERRCODE = 'P0010';
    END IF;
    IF v_llave.titular_id <> NEW.firmado_por THEN
        RAISE EXCEPTION 'La llave % no pertenece a quien firma', v_llave.kid USING ERRCODE = 'P0011';
    END IF;
    SELECT r.base INTO v_rol FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = NEW.firmado_por;
    IF NEW.tipo IN ('cedula', 'no_adeudo') AND v_rol <> 'DIR' THEN
        RAISE EXCEPTION 'Solo el Director firma cédulas y constancias' USING ERRCODE = 'P0012';
    END IF;
    IF NEW.carga_firmada ->> 'folio' IS DISTINCT FROM NEW.folio THEN
        RAISE EXCEPTION 'La carga firmada no corresponde al folio' USING ERRCODE = 'P0013';
    END IF;
    -- un documento nuevo de cédula o constancia sustituye al vigente del mismo predio
    IF NEW.tipo IN ('cedula', 'no_adeudo') THEN
        UPDATE tramites.documento_emitido SET estado = 'sustituido'
         WHERE predio_id = NEW.predio_id AND tipo = NEW.tipo AND estado = 'vigente';
    END IF;
    RETURN NEW;
END $$;

