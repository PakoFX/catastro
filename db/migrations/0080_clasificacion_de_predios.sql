-- EVE-11 (RF-MOV-06): cambiar la clasificación de un predio (privado, dominio público municipal, ejido o institución).
-- El Gestor lo propone con su motivo; solo el Director lo autoriza o lo rechaza, y hasta entonces el predio no cambia.
-- Propuesta y cambio quedan en la bitácora (aud_propuesta_clasificacion y aud_predio).

INSERT INTO seguridad.permiso (permiso, descripcion) VALUES
    ('movimiento:autorizar:exento', 'Autorizar o rechazar el cambio de clasificación de un bien municipal, ejido o institución');
INSERT INTO seguridad.rol_permiso (rol_id, permiso)
SELECT rol_id, 'movimiento:autorizar:exento' FROM seguridad.rol WHERE clave = 'DIR';

CREATE TABLE padron.propuesta_clasificacion (
    propuesta_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id       bigint NOT NULL REFERENCES cartografia.predio,
    anterior        catalogo.tipo_registro NOT NULL,
    nueva           catalogo.tipo_registro NOT NULL,
    motivo          text NOT NULL CHECK (length(trim(motivo)) BETWEEN 5 AND 2000),
    propuesta_por   bigint NOT NULL REFERENCES seguridad.usuario,
    propuesta_en    timestamptz NOT NULL DEFAULT now(),
    estado          text NOT NULL DEFAULT 'por_autorizar' CHECK (estado IN ('por_autorizar', 'aprobada', 'rechazada')),
    decidida_por    bigint REFERENCES seguridad.usuario,
    decidida_en     timestamptz,
    motivo_decision text,
    CONSTRAINT cambia_algo CHECK (anterior <> nueva),
    CONSTRAINT decide_otra_persona CHECK (decidida_por IS NULL OR decidida_por <> propuesta_por),
    CONSTRAINT decision_completa CHECK ((estado = 'por_autorizar') = (decidida_por IS NULL)),
    CONSTRAINT rechazo_con_motivo CHECK (estado <> 'rechazada' OR length(trim(motivo_decision)) >= 5)
);
-- Una sola propuesta pendiente por predio.
CREATE UNIQUE INDEX propuesta_clasificacion_pendiente_ux ON padron.propuesta_clasificacion (predio_id) WHERE estado = 'por_autorizar';
CREATE INDEX propuesta_clasificacion_estado_ix ON padron.propuesta_clasificacion (estado, propuesta_id DESC);
ALTER TABLE padron.propuesta_clasificacion ENABLE ROW LEVEL SECURITY;
CREATE POLICY clasificacion_ver ON padron.propuesta_clasificacion FOR SELECT USING (seguridad.rol_actual() IN ('GES', 'DIR'));
CREATE POLICY clasificacion_alta ON padron.propuesta_clasificacion FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND propuesta_por = seguridad.usuario_actual() AND estado = 'por_autorizar');
GRANT SELECT, INSERT ON padron.propuesta_clasificacion TO catastro_app;
GRANT USAGE ON SEQUENCE padron.propuesta_clasificacion_propuesta_id_seq TO catastro_app;
CREATE TRIGGER aud_propuesta_clasificacion AFTER INSERT OR UPDATE ON padron.propuesta_clasificacion
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('propuesta_id');

-- El Director decide. Regresa el motivo si no se puede; NULL si se aplicó. Al aprobar, el predio cambia de
-- clasificación solo si sigue con la que tenía al proponerse.
CREATE FUNCTION padron.decidir_clasificacion(p_propuesta bigint, p_aprueba boolean, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v padron.propuesta_clasificacion;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'DIR' THEN
        RETURN 'no_encontrada';
    END IF;
    SELECT * INTO v FROM padron.propuesta_clasificacion WHERE propuesta_id = p_propuesta FOR UPDATE;
    IF NOT FOUND THEN
        RETURN 'no_encontrada';
    ELSIF v.estado <> 'por_autorizar' THEN
        RETURN 'La propuesta ya se decidió';
    ELSIF v.propuesta_por = seguridad.usuario_actual() THEN
        RETURN 'Quien propone no puede decidir';
    END IF;
    IF p_aprueba THEN
        UPDATE cartografia.predio SET tipo_registro = v.nueva
         WHERE predio_id = v.predio_id AND tipo_registro = v.anterior AND estado <> 'baja';
        IF NOT FOUND THEN
            RETURN 'El predio cambió desde que se propuso; recházala y que el Gestor proponga de nuevo';
        END IF;
    END IF;
    UPDATE padron.propuesta_clasificacion
       SET estado = CASE WHEN p_aprueba THEN 'aprobada' ELSE 'rechazada' END,
           decidida_por = seguridad.usuario_actual(), decidida_en = now(), motivo_decision = nullif(trim(p_motivo), '')
     WHERE propuesta_id = p_propuesta;
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION padron.decidir_clasificacion(bigint, boolean, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.decidir_clasificacion(bigint, boolean, text) TO catastro_app;
