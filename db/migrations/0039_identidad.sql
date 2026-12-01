-- =====================================================================
-- 0039 · Registro sin apartar identidades y validación (RF-CTA-13, RF-MOR-01/02)
--
-- Registrarse ya no toca el padrón: la cuenta nace con una persona
-- provisional (CURP o RFC solo declarados). Se une a la persona del padrón
-- cuando prueba quién es: con el folio de un recibo suyo, con un Gestor o
-- al autorizarse su primer alta o cambio de propietario.
-- =====================================================================
ALTER TABLE padron.persona
    ADD COLUMN provisional    boolean NOT NULL DEFAULT false,
    ADD COLUMN curp_declarada char(18),
    ADD COLUMN rfc_declarado  varchar(13),
    DROP CONSTRAINT fisica_ok,
    DROP CONSTRAINT moral_ok,
    ADD CONSTRAINT fisica_ok CHECK (tipo_persona <> 'fisica' OR (nombres IS NOT NULL AND apellido_paterno IS NOT NULL
        AND (curp IS NOT NULL OR (provisional AND curp_declarada IS NOT NULL)))),
    ADD CONSTRAINT moral_ok CHECK (tipo_persona <> 'moral' OR (razon_social IS NOT NULL AND representante_id IS NOT NULL
        AND CASE WHEN provisional THEN coalesce(length(rfc_declarado), 0) = 12 ELSE length(rfc) = 12 END)),
    ADD CONSTRAINT provisional_sin_clave CHECK (NOT provisional OR (curp IS NULL AND rfc IS NULL));
CREATE INDEX persona_curp_declarada_ix ON padron.persona (curp_declarada) WHERE provisional;
CREATE INDEX persona_rfc_declarado_ix ON padron.persona (rfc_declarado) WHERE provisional;

CREATE TABLE seguridad.validacion_identidad (
    usuario_id    bigint PRIMARY KEY REFERENCES seguridad.usuario,
    estado        text NOT NULL CHECK (estado IN ('por_revisar', 'observada', 'validada', 'rechazada')),
    motivo        text,
    revisada_por  bigint REFERENCES seguridad.usuario,
    revisada_en   timestamptz,
    enviada_en    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT decision_con_motivo CHECK (estado NOT IN ('observada', 'rechazada') OR motivo IS NOT NULL),
    CONSTRAINT nadie_se_valida CHECK (revisada_por IS NULL OR revisada_por <> usuario_id)
);
CREATE TABLE seguridad.documento_identidad (
    documento_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id   bigint NOT NULL REFERENCES seguridad.usuario,
    clave        text NOT NULL CHECK (clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER', 'CONSTANCIA_RFC')),
    storage_key  text NOT NULL UNIQUE,
    sha256       bytea NOT NULL,
    mime         text NOT NULL CHECK (mime IN ('application/pdf', 'image/jpeg', 'image/png')),
    bytes        integer NOT NULL CHECK (bytes BETWEEN 1 AND 15728640),
    subido_en    timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX documento_identidad_usuario_ix ON seguridad.documento_identidad (usuario_id, clave, documento_id DESC);
ALTER TABLE seguridad.validacion_identidad ENABLE ROW LEVEL SECURITY;
ALTER TABLE seguridad.documento_identidad ENABLE ROW LEVEL SECURITY;
CREATE POLICY validacion_ver ON seguridad.validacion_identidad FOR SELECT
    USING (seguridad.rol_actual() = 'GES' OR usuario_id = seguridad.usuario_actual());
CREATE POLICY validacion_enviar ON seguridad.validacion_identidad FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' OR (usuario_id = seguridad.usuario_actual() AND estado = 'por_revisar'));
CREATE POLICY validacion_cambio ON seguridad.validacion_identidad FOR UPDATE
    USING (seguridad.rol_actual() = 'GES' OR (usuario_id = seguridad.usuario_actual() AND estado IN ('por_revisar', 'observada')))
    WITH CHECK (seguridad.rol_actual() = 'GES' OR (usuario_id = seguridad.usuario_actual() AND estado = 'por_revisar'));
CREATE POLICY documento_identidad_ver ON seguridad.documento_identidad FOR SELECT
    USING (seguridad.rol_actual() = 'GES' OR usuario_id = seguridad.usuario_actual());
CREATE POLICY documento_identidad_alta ON seguridad.documento_identidad FOR INSERT
    WITH CHECK (usuario_id = seguridad.usuario_actual());
GRANT SELECT, INSERT, UPDATE ON seguridad.validacion_identidad TO catastro_app;
GRANT SELECT, INSERT ON seguridad.documento_identidad TO catastro_app;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA seguridad TO catastro_app;
CREATE TRIGGER aud_validacion_identidad AFTER INSERT OR UPDATE ON seguridad.validacion_identidad
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('usuario_id');

INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('identidad:validar:todos', 'Validar la identidad de personas morales y ciudadanos');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'identidad:validar:todos' FROM seguridad.rol WHERE clave = 'GES';

-- Une la cuenta a su persona del padrón (o la crea ahí). Regresa el motivo si no se puede.
CREATE FUNCTION seguridad.probar_identidad(p_usuario bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v padron.persona;
    v_destino bigint;
    v_rep bigint;
BEGIN
    -- Cada quien prueba lo suyo (con su recibo); lo de otro, solo el Gestor que revisó o el Director que autoriza.
    IF NOT coalesce(seguridad.rol_actual() IN ('GES', 'DIR') AND p_usuario <> seguridad.usuario_actual()
                    OR seguridad.rol_actual() = 'CIU' AND p_usuario = seguridad.usuario_actual(), false) THEN
        RAISE EXCEPTION 'no te toca probar esa identidad' USING ERRCODE = 'P0020';
    END IF;
    SELECT p.* INTO v FROM seguridad.usuario u JOIN padron.persona p USING (persona_id)
     WHERE u.usuario_id = p_usuario FOR UPDATE OF u, p;
    IF v.provisional THEN
        SELECT persona_id INTO v_destino FROM padron.persona
         WHERE tipo_persona = v.tipo_persona
           AND CASE WHEN v.tipo_persona = 'fisica' THEN curp = v.curp_declarada ELSE rfc = v.rfc_declarado END
           FOR UPDATE;
        IF v_destino IS NULL THEN
            -- El representante también deja de ser provisional; si ya está en el padrón, se usa ese.
            IF v.tipo_persona = 'moral' THEN
                SELECT coalesce(f.persona_id, r.persona_id) INTO v_rep
                  FROM padron.persona r LEFT JOIN padron.persona f ON f.curp = r.curp_declarada
                 WHERE r.persona_id = v.representante_id;
                UPDATE padron.persona SET provisional = false, curp = curp_declarada
                 WHERE persona_id = v_rep AND provisional;
            END IF;
            UPDATE padron.persona
               SET provisional = false, curp = curp_declarada, representante_id = coalesce(v_rep, representante_id),
                   rfc = CASE WHEN EXISTS (SELECT 1 FROM padron.persona o WHERE o.rfc = v.rfc_declarado) THEN NULL ELSE rfc_declarado END
             WHERE persona_id = v.persona_id;
        ELSIF EXISTS (SELECT 1 FROM seguridad.usuario WHERE persona_id = v_destino) THEN
            RETURN 'Ya hay una cuenta con esa identidad; hay que entrar con ella o recuperarla';
        ELSE
            UPDATE seguridad.usuario SET persona_id = v_destino WHERE usuario_id = p_usuario;
            UPDATE tramites.tramite SET titular_id = v_destino WHERE titular_id = v.persona_id;
            UPDATE padron.predio_vinculado SET persona_id = v_destino WHERE persona_id = v.persona_id;
        END IF;
    END IF;
    UPDATE seguridad.usuario SET identidad_probada = true WHERE usuario_id = p_usuario;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION seguridad.probar_identidad(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION seguridad.probar_identidad(bigint) TO catastro_app;

-- Las cuentas de la 0.7.0 sin probar liberan a la persona del padrón.
DO $$
DECLARE
    u record;
    v_nueva bigint;
BEGIN
    FOR u IN SELECT x.usuario_id, p.* FROM seguridad.usuario x JOIN padron.persona p USING (persona_id) WHERE NOT x.identidad_probada LOOP
        INSERT INTO padron.persona (tipo_persona, nombres, apellido_paterno, apellido_materno, razon_social, representante_id,
                                    provisional, curp_declarada, rfc_declarado)
        VALUES (u.tipo_persona, u.nombres, u.apellido_paterno, u.apellido_materno, u.razon_social, u.representante_id, true, u.curp, u.rfc)
        RETURNING persona_id INTO v_nueva;
        UPDATE seguridad.usuario SET persona_id = v_nueva WHERE usuario_id = u.usuario_id;
        UPDATE tramites.tramite SET titular_id = v_nueva WHERE solicitante_id = u.usuario_id AND titular_id = u.persona_id;
        UPDATE padron.predio_vinculado SET persona_id = v_nueva WHERE persona_id = u.persona_id;
    END LOOP;
END $$;

-- RF-MOR-02: sin validar, la persona moral no ve predios (ni vinculados ni de instrumento).
ALTER POLICY predio_ciudadano_vinculado ON cartografia.predio
    USING (seguridad.rol_actual() IN ('CIU', 'MOR') AND (seguridad.rol_actual() = 'CIU' OR seguridad.dueno_actual() IS NOT NULL)
           AND EXISTS (SELECT 1 FROM padron.predio_vinculado v
                        WHERE v.predio_id = predio.predio_id AND v.persona_id = seguridad.persona_actual()));
ALTER POLICY predio_notaria ON cartografia.predio
    USING (seguridad.rol_actual() = 'MOR' AND seguridad.dueno_actual() IS NOT NULL AND EXISTS (
        SELECT 1 FROM padron.instrumento_predio ip
          JOIN padron.instrumento_publico i USING (instrumento_id)
          JOIN seguridad.usuario u ON u.notaria_id = i.notaria_id
         WHERE ip.predio_id = predio.predio_id AND u.usuario_id = seguridad.usuario_actual()));

-- ... ni tramita. La API avisa antes; esto es la red.
CREATE FUNCTION tramites.fn_moral_validada() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
                WHERE u.usuario_id = NEW.solicitante_id AND r.base = 'MOR' AND NOT u.identidad_probada) THEN
        RAISE EXCEPTION 'la cuenta de persona moral aún no está validada' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER moral_validada BEFORE INSERT ON tramites.tramite FOR EACH ROW EXECUTE FUNCTION tramites.fn_moral_validada();

-- Separación de funciones: validar identidades es del Gestor, nunca del Administrador.
CREATE OR REPLACE FUNCTION seguridad.fn_permiso_prohibido(p_base char(3), p_permiso text) RETURNS boolean
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_base
        WHEN 'ADM' THEN p_permiso ~ '^(tramite|cedula|movimiento|controversia|pago|recibo|cobro|identidad):'
        WHEN 'GES' THEN p_permiso ~ '^(pago:resolver|recibo:cancelar|cobro:autorizar|movimiento:autorizar|cedula:firmar|controversia:resolver):'
        WHEN 'DIR' THEN p_permiso ~ '^(pago:proponer|recibo:pedir_cancelacion|cobro:proponer|predio:trazar|ot:abrir|cedula:editar):'
        ELSE false END
$$;
