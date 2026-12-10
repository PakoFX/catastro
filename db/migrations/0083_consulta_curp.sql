-- #212 (RF-CTA-05, ERS §9): la CURP que se declara al registrarse se confirma con RENAPO vía proveedor.
-- La consulta la hace el worker (trabajo `consultar_curp`), nunca la petición del usuario (ERS §9.2).
--
-- 1. `seguridad.consulta_curp`: lo último que dijo RENAPO de cada CURP. Lo lee el Gestor al validar la identidad.
-- 2. `tramites.validacion_externa` guarda cada llamada; acepta los resultados nuevos.
-- 3. `seguridad.probar_identidad` no prueba una identidad cuya CURP RENAPO no reconoce o dio de baja.
--    Cubre las dos vías: el Gestor que valida y el ciudadano que se prueba con su recibo.

CREATE TABLE seguridad.consulta_curp (
    curp          char(18) PRIMARY KEY,
    resultado     text NOT NULL CHECK (resultado IN ('coincide', 'nombre_distinto', 'no_encontrada', 'dada_de_baja', 'sin_respuesta')),
    proveedor     text NOT NULL,
    consultada_en timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE seguridad.consulta_curp ENABLE ROW LEVEL SECURITY;
-- La escribe y la lee el worker (PgSistema); el Gestor la lee para decidir. Nadie más.
CREATE POLICY consulta_curp_sistema ON seguridad.consulta_curp
    USING (coalesce(seguridad.rol_actual(), '') = '' AND current_setting('app.sistema', true) = 'si')
    WITH CHECK (coalesce(seguridad.rol_actual(), '') = '' AND current_setting('app.sistema', true) = 'si');
CREATE POLICY consulta_curp_gestor ON seguridad.consulta_curp FOR SELECT
    USING (seguridad.rol_actual() = 'GES');
GRANT SELECT, INSERT, UPDATE ON seguridad.consulta_curp TO catastro_app;
CREATE TRIGGER aud_consulta_curp AFTER INSERT OR UPDATE ON seguridad.consulta_curp
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('curp');

ALTER TABLE tramites.validacion_externa DROP CONSTRAINT validacion_externa_resultado_check;
ALTER TABLE tramites.validacion_externa ADD CONSTRAINT validacion_externa_resultado_check
    CHECK (resultado IN ('coincide', 'no_coincide', 'error', 'timeout', 'nombre_distinto', 'no_encontrada', 'dada_de_baja'));

-- Igual que en 0039, más el candado de RENAPO después de revisar quién prueba.
CREATE OR REPLACE FUNCTION seguridad.probar_identidad(p_usuario bigint) RETURNS text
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
    -- RF-CTA-05: la CURP de la persona física (o del representante de la moral) que RENAPO niega no se prueba.
    IF EXISTS (SELECT 1 FROM padron.persona f
                 JOIN seguridad.consulta_curp c ON c.curp = coalesce(f.curp, f.curp_declarada)
                WHERE f.persona_id = coalesce(v.representante_id, v.persona_id)
                  AND c.resultado IN ('no_encontrada', 'dada_de_baja')) THEN
        RETURN 'RENAPO no reconoce esa CURP o está dada de baja; la persona debe corregirla antes de validar';
    END IF;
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
