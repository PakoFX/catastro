-- =====================================================================
-- 0009 · Vinculación de predios (RF-VIN-01/02) y capa pública de calles
--
-- Vincular NO es ser propietario: `padron.propietario_predio` es la
-- propiedad legal (porcentajes que suman 100); `padron.predio_vinculado`
-- es el acceso que un ciudadano gana al probar que conoce la CURP/RFC del
-- propietario Y el folio del último recibo predial. RLS lo suma como otra
-- política de lectura del predio.
-- =====================================================================

CREATE TABLE padron.predio_vinculado (
    vinculo_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    persona_id      bigint NOT NULL REFERENCES padron.persona,      -- quien vincula (persona de la cuenta)
    predio_id       bigint NOT NULL REFERENCES cartografia.predio,
    propietario_id  bigint NOT NULL REFERENCES padron.persona,      -- de quién se probó conocer el dato
    medio           text NOT NULL CHECK (medio IN ('curp', 'rfc')),
    vinculado_en    timestamptz NOT NULL DEFAULT now(),
    UNIQUE (persona_id, predio_id)
);

-- Intentos de vinculación: 5 fallidos en una hora bloquean (como el login, RF-CTA-06).
CREATE TABLE seguridad.intento_vinculacion (
    intento_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id   bigint NOT NULL REFERENCES seguridad.usuario,
    exito        boolean NOT NULL,
    creado_en    timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX intento_vinculacion_fallidos_ix ON seguridad.intento_vinculacion (usuario_id, creado_en) WHERE NOT exito;

CREATE POLICY predio_ciudadano_vinculado ON cartografia.predio FOR SELECT
    USING (seguridad.rol_actual() = 'CIU' AND EXISTS (
        SELECT 1 FROM padron.predio_vinculado v
        WHERE v.predio_id = predio.predio_id
          AND v.persona_id = seguridad.persona_actual()));

-- El ciudadano todavía no ve el predio (RLS): la búsqueda corre con permisos
-- del dueño y solo regresa ids si AMBOS datos coinciden. El folio es el del
-- último bimestre pagado.
CREATE FUNCTION padron.predio_para_vincular(p_curp text, p_rfc text, p_folio text)
RETURNS TABLE (predio_id bigint, propietario_id bigint, medio text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
    SELECT pp.predio_id, pe.persona_id, CASE WHEN pe.curp = p_curp THEN 'curp' ELSE 'rfc' END
      FROM padron.persona pe
      JOIN padron.propietario_predio pp ON pp.persona_id = pe.persona_id AND upper_inf(pp.vigencia)
      JOIN cartografia.predio p ON p.predio_id = pp.predio_id AND p.estado <> 'baja'
     WHERE (pe.curp = p_curp OR pe.rfc = p_rfc)
       AND (SELECT h.folio_recibo FROM padron.historial_predial h
             WHERE h.predio_id = pp.predio_id AND h.folio_recibo IS NOT NULL
             ORDER BY h.ejercicio DESC, h.periodo DESC LIMIT 1) = p_folio
     LIMIT 1
$$;
REVOKE EXECUTE ON FUNCTION padron.predio_para_vincular(text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION padron.predio_para_vincular(text, text, text) TO catastro_app;

GRANT SELECT, INSERT ON padron.predio_vinculado TO catastro_app;
GRANT SELECT, INSERT ON seguridad.intento_vinculacion TO catastro_app;

CREATE TRIGGER aud_predio_vinculado AFTER INSERT ON padron.predio_vinculado
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('vinculo_id');

-- Calles para Martin: tramo + nombre (sin datos de personas ni de predios).
CREATE VIEW cartografia.v_calle_publica AS
SELECT t.tramo_id, c.nombre, c.tipo_vialidad, t.geom
  FROM cartografia.tramo_calle t
  JOIN cartografia.calle c USING (calle_id);
GRANT SELECT ON cartografia.v_calle_publica TO catastro_martin;
