-- =====================================================================
-- 0040 · Casos, visitas, rechazos, diferencia y devolución
-- (RF-CAS-01..04, RF-MOV-08, RF-MOV-09, RF-MOV-11, ADR-0007)
-- =====================================================================

-- 1) Caso: quién lo lleva -------------------------------------------------
ALTER TABLE tramites.tramite
    ADD COLUMN asignado_a  bigint REFERENCES seguridad.usuario,
    ADD COLUMN asignado_en timestamptz,
    ADD COLUMN causa_baja  text CHECK (causa_baja IN ('duplicado', 'error_registro', 'via_publica', 'sentencia')),
    ADD CONSTRAINT nadie_lleva_lo_suyo CHECK (asignado_a IS NULL OR asignado_a <> solicitante_id);
CREATE INDEX tramite_asignado_ix ON tramites.tramite (asignado_a);
-- Los que ya atendía alguien siguen siendo suyos.
UPDATE tramites.tramite t SET asignado_a = t.atendido_por, asignado_en = now()
  FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id)
 WHERE u.usuario_id = t.atendido_por AND r.base = 'GES' AND t.atendido_por <> t.solicitante_id
   AND t.estado NOT IN ('emitido', 'rechazado', 'vencido', 'cancelado');

-- 2) Documentos que pide el Gestor (RF-CAS-02) ----------------------------
CREATE TABLE tramites.documento_solicitado (
    tramite_id        bigint NOT NULL REFERENCES tramites.tramite,
    tipo_documento_id smallint NOT NULL REFERENCES catalogo.tipo_documento,
    motivo            text NOT NULL CHECK (length(trim(motivo)) >= 5),
    pedido_por        bigint NOT NULL REFERENCES seguridad.usuario,
    pedido_en         timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (tramite_id, tipo_documento_id)
);
ALTER TABLE tramites.documento_solicitado ENABLE ROW LEVEL SECURITY;
CREATE POLICY solicitado_ver ON tramites.documento_solicitado FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = documento_solicitado.tramite_id));
CREATE POLICY solicitado_alta ON tramites.documento_solicitado FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND pedido_por = seguridad.usuario_actual());
GRANT SELECT, INSERT ON tramites.documento_solicitado TO catastro_app;

-- Documentos según el motivo del cambio de propietario (RF-MOV-11).
ALTER TABLE catalogo.requisito_tramite ADD COLUMN motivos text[];
INSERT INTO catalogo.tipo_documento (clave, nombre, aplica_a) VALUES
    ('ADJUDICACION', 'Escritura de adjudicación por herencia', 'ambas'),
    ('SENTENCIA', 'Sentencia firme de un juez', 'ambas')
ON CONFLICT (clave) DO NOTHING;
UPDATE catalogo.requisito_tramite SET motivos = ARRAY['compra']
 WHERE tipo_tramite = 'cambio_propietario' AND tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = 'ESCRITURA');
INSERT INTO catalogo.requisito_tramite (tipo_tramite, tipo_documento_id, tipo_persona, obligatorio, motivos)
SELECT 'cambio_propietario', d.tipo_documento_id, NULL, true, ARRAY[v.motivo]
  FROM (VALUES ('ADJUDICACION', 'herencia'), ('SENTENCIA', 'sentencia')) AS v(clave, motivo)
  JOIN catalogo.tipo_documento d USING (clave)
ON CONFLICT DO NOTHING;

-- 3) Visitas (RF-CAS-03) --------------------------------------------------
CREATE TABLE tramites.visita (
    visita_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id     bigint NOT NULL REFERENCES tramites.tramite,
    programada     timestamptz NOT NULL,
    nota           text,
    programada_por bigint NOT NULL REFERENCES seguridad.usuario,
    procede        boolean,
    resultado      text,
    realizada_por  bigint REFERENCES seguridad.usuario,
    realizada_en   timestamptz,
    creado_en      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT resultado_completo CHECK ((procede IS NULL) = (resultado IS NULL) AND (procede IS NULL) = (realizada_por IS NULL)
        AND (procede IS NULL) = (realizada_en IS NULL))
);
CREATE INDEX visita_tramite_ix ON tramites.visita (tramite_id);
CREATE UNIQUE INDEX visita_una_pendiente ON tramites.visita (tramite_id) WHERE procede IS NULL;
ALTER TABLE tramites.visita ENABLE ROW LEVEL SECURITY;
CREATE POLICY visita_ver ON tramites.visita FOR SELECT
    USING (EXISTS (SELECT 1 FROM tramites.tramite t WHERE t.tramite_id = visita.tramite_id));
CREATE POLICY visita_alta ON tramites.visita FOR INSERT
    WITH CHECK (seguridad.rol_actual() = 'GES' AND programada_por = seguridad.usuario_actual());
CREATE POLICY visita_cambio ON tramites.visita FOR UPDATE USING (seguridad.rol_actual() = 'GES');
GRANT SELECT, INSERT, UPDATE ON tramites.visita TO catastro_app;
GRANT USAGE ON ALL SEQUENCES IN SCHEMA tramites TO catastro_app;
CREATE TRIGGER aud_visita AFTER INSERT OR UPDATE ON tramites.visita
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('visita_id');

-- 4) Oposición en ventanilla y controversia en espera (RF-MOV-09) ---------
ALTER TABLE tramites.oposicion
    ADD COLUMN registrada_por bigint REFERENCES seguridad.usuario,
    ADD COLUMN espera         text CHECK (espera IN ('pruebas', 'juez')),
    ADD COLUMN espera_motivo  text,
    ADD COLUMN espera_hasta   date,
    ADD CONSTRAINT espera_con_motivo CHECK (espera IS NULL OR (espera_motivo IS NOT NULL AND opuesta_en IS NOT NULL)),
    ADD CONSTRAINT pruebas_con_fecha CHECK (espera IS DISTINCT FROM 'pruebas' OR espera_hasta IS NOT NULL);

-- El dueño se opone en persona: el Gestor la registra con su CURP o RFC. Mismas reglas que tramites.oponerse.
CREATE FUNCTION tramites.oponerse_en_ventanilla(p_folio text, p_identificador text, p_motivo text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    v_tramite bigint;
    v_predio  bigint;
    v_plazo   date;
    v_opuesta timestamptz;
    v_persona bigint;
BEGIN
    IF seguridad.rol_actual() IS DISTINCT FROM 'GES' THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT t.tramite_id, tp.predio_id, o.plazo, o.opuesta_en INTO v_tramite, v_predio, v_plazo, v_opuesta
      FROM tramites.tramite t
      JOIN tramites.oposicion o USING (tramite_id)
      JOIN tramites.tramite_predio tp USING (tramite_id)
     WHERE t.folio = p_folio AND t.tipo = 'cambio_propietario' AND t.estado = 'por_autorizar' AND t.solicitante_id <> seguridad.usuario_actual()
       FOR UPDATE OF o;
    IF v_tramite IS NULL THEN
        RETURN 'no_encontrado';
    END IF;
    SELECT pe.persona_id INTO v_persona
      FROM padron.persona pe
      JOIN padron.propietario_predio pp ON pp.persona_id = pe.persona_id AND pp.predio_id = v_predio AND upper_inf(pp.vigencia)
     WHERE pe.curp = p_identificador OR pe.rfc = p_identificador LIMIT 1;
    IF v_persona IS NULL THEN
        RETURN 'Esa persona no es dueña vigente del predio';
    ELSIF v_opuesta IS NOT NULL THEN
        RETURN 'Ya hay una oposición registrada';
    ELSIF v_plazo < current_date THEN
        RETURN 'El plazo para oponerse terminó';
    END IF;
    UPDATE tramites.oposicion
       SET persona_id = v_persona, motivo = p_motivo, opuesta_en = now(), registrada_por = seguridad.usuario_actual()
     WHERE tramite_id = v_tramite;
    UPDATE cartografia.predio SET estado = 'en_controversia' WHERE predio_id = v_predio AND estado = 'activo';
    RETURN NULL;
END $$;
REVOKE EXECUTE ON FUNCTION tramites.oponerse_en_ventanilla(text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION tramites.oponerse_en_ventanilla(text, text, text) TO catastro_app;

-- 5) Diferencia si el terreno mide más (RF-MOV-08) ------------------------
ALTER TABLE catalogo.tarifa
    ADD COLUMN base_m2   numeric(12,2) CHECK (base_m2 > 0),
    ADD COLUMN bloque_m2 numeric(12,2) CHECK (bloque_m2 > 0);
UPDATE catalogo.tarifa SET base_m2 = 1000 WHERE tipo_tramite = 'alta' AND concepto = 'Plano catastral (hasta 1,000 m²)';
UPDATE catalogo.tarifa SET bloque_m2 = 100 WHERE tipo_tramite = 'alta' AND concepto = 'Plano: cada 100 m² adicionales';
-- Una tarifa nueva del mismo concepto hereda la medida.
CREATE FUNCTION catalogo.fn_tarifa_medida() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.base_m2 IS NULL AND NEW.bloque_m2 IS NULL THEN
        SELECT t.base_m2, t.bloque_m2 INTO NEW.base_m2, NEW.bloque_m2 FROM catalogo.tarifa t
         WHERE t.tipo_tramite = NEW.tipo_tramite AND t.concepto = NEW.concepto ORDER BY t.tarifa_id DESC LIMIT 1;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER tarifa_medida BEFORE INSERT ON catalogo.tarifa FOR EACH ROW EXECUTE FUNCTION catalogo.fn_tarifa_medida();

-- 6) Devolución por Openpay cuando se rechaza sin plano hecho -------------
ALTER TABLE pagos.pago
    ADD COLUMN devolucion_pedida_en timestamptz,
    ADD COLUMN devolucion_por       bigint REFERENCES seguridad.usuario,
    ADD COLUMN devolucion_motivo    text,
    ADD CONSTRAINT devolucion_completa CHECK ((devolucion_pedida_en IS NULL) = (devolucion_por IS NULL)
        AND (devolucion_pedida_en IS NULL) = (devolucion_motivo IS NULL));

CREATE OR REPLACE VIEW pagos.v_discrepancia WITH (security_invoker = true) AS
SELECT *
  FROM (SELECT p.pago_id, p.openpay_id, t.folio, p.metodo::text AS metodo, p.monto,
               o.monto AS monto_orden, p.completado_en,
               CASE
                   WHEN p.devolucion_pedida_en IS NOT NULL THEN 'Se rechazó sin hacer el plano: devolver'
                   WHEN p.monto <> o.monto THEN 'El monto cobrado no coincide con la orden'
                   WHEN o.estado <> 'pagada' THEN 'Cobro sobre una orden ' || o.estado::text
                   WHEN count(*) FILTER (WHERE p.monto = o.monto) OVER (
                       PARTITION BY o.orden_pago_id ORDER BY p.completado_en, p.pago_id) > 1
                       THEN 'Cobro duplicado: la orden ya estaba pagada; devolver en Openpay'
                   WHEN t.estado = 'por_pagar' THEN 'Orden pagada pero el trámite no avanzó'
               END AS motivo,
               p.propuesta, p.propuesta_por
          FROM pagos.pago p
          JOIN pagos.orden_pago o USING (orden_pago_id)
          JOIN tramites.tramite t USING (tramite_id)
         WHERE p.estado = 'completed' AND p.resuelto_en IS NULL) d
 WHERE motivo IS NOT NULL;

-- 7) Un Gestor solo cambia lo que está libre o lleva él --------------------
CREATE FUNCTION tramites.fn_caso_de_otro() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF seguridad.rol_actual() = 'GES' AND NEW.estado IS DISTINCT FROM OLD.estado
       AND OLD.asignado_a IS NOT NULL AND OLD.asignado_a <> seguridad.usuario_actual()
       AND OLD.solicitante_id <> seguridad.usuario_actual() THEN
        RAISE EXCEPTION 'este caso lo lleva otro gestor' USING ERRCODE = 'P0020';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER caso_de_otro BEFORE UPDATE ON tramites.tramite FOR EACH ROW EXECUTE FUNCTION tramites.fn_caso_de_otro();
