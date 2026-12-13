-- #918 (RF-DOC-08): lo que la persona ya entregó no se le vuelve a pedir.
-- 1. De «Mi identidad»: la INE de la persona física y, de la persona moral, el acta constitutiva, el poder y la
--    constancia del RFC (antes solo la INE de la persona física).
-- 2. De un trámite anterior del mismo solicitante, titular y predio: la escritura y el croquis ya aprobados y
--    vigentes. `tomado_de` dice de qué documento salió; el archivo se comparte, como el de «Mi identidad».
-- Cada expediente conserva su propia revisión: el Gestor coteja y revisa la vigencia en el trámite nuevo. Se pide de
-- nuevo si falta, si se rechaza, si vence o si el Gestor lo solicita (RF-CAS-02).
ALTER TABLE tramites.documento
    ADD COLUMN tomado_de bigint REFERENCES tramites.documento (documento_id);

DROP INDEX tramites.documento_storage_key_propio_uq;
CREATE UNIQUE INDEX documento_storage_key_propio_uq
    ON tramites.documento (storage_key) WHERE NOT de_mi_identidad AND tomado_de IS NULL;
CREATE INDEX documento_tomado_de_ix ON tramites.documento (tomado_de) WHERE tomado_de IS NOT NULL;

-- Los documentos de «Mi identidad» que pide el trámite, al crearlo.
CREATE OR REPLACE FUNCTION tramites.fn_guardar_requisitos() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, tipo_persona, obligatorio, condicion, motivos)
    SELECT NEW.tramite_id, r.tipo_documento_id, r.tipo_persona, r.obligatorio, r.condicion, r.motivos
      FROM catalogo.requisito_tramite r WHERE r.tipo_tramite = NEW.tipo;

    IF NEW.solicitante_id = seguridad.usuario_actual() AND NOT NEW.de_oficio THEN
        INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, subido_en, de_mi_identidad)
        SELECT NEW.tramite_id, r.tipo_documento_id, di.storage_key, di.sha256, di.mime, di.bytes, di.subido_en, true
          FROM tramites.requisito_del_tramite r
          JOIN catalogo.tipo_documento td USING (tipo_documento_id)
          JOIN seguridad.usuario u ON u.usuario_id = NEW.solicitante_id
          JOIN seguridad.rol rol ON rol.rol_id = u.rol_id AND rol.base IN ('CIU', 'MOR')
          -- El titular es la persona de la cuenta o la empresa que representa.
          JOIN padron.persona p ON p.persona_id = NEW.titular_id
                               AND (p.persona_id = u.persona_id OR p.representante_id = u.persona_id)
          JOIN seguridad.validacion_identidad v ON v.usuario_id = u.usuario_id AND v.estado IN ('validada', 'por_revisar')
          JOIN LATERAL (
               SELECT d.storage_key, d.sha256, d.mime, d.bytes, d.subido_en
                 FROM seguridad.documento_identidad d
                WHERE d.usuario_id = u.usuario_id AND d.clave = td.clave
                ORDER BY d.documento_id DESC
                LIMIT 1 FOR SHARE OF d
          ) di ON true
         WHERE r.tramite_id = NEW.tramite_id
           AND td.clave IN ('INE', 'ACTA_CONSTITUTIVA', 'PODER', 'CONSTANCIA_RFC') AND NOT td.consulta_sistema
           AND (r.tipo_persona IS NULL OR r.tipo_persona = p.tipo_persona)
           AND (r.motivos IS NULL OR coalesce(NEW.motivo_cambio, 'compra') = ANY (r.motivos));
    END IF;
    RETURN NULL;
END $$;

-- Los documentos del predio ya aprobados en un trámite anterior: al ligar el predio al trámite nuevo.
CREATE FUNCTION tramites.fn_reutilizar_documentos_del_predio() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, subido_en, fecha_vigencia, tomado_de)
    SELECT t.tramite_id, r.tipo_documento_id, o.storage_key, o.sha256, o.mime, o.bytes, o.subido_en, o.fecha_vigencia, o.documento_id
      FROM tramites.tramite t
      JOIN tramites.requisito_del_tramite r ON r.tramite_id = t.tramite_id
      JOIN catalogo.tipo_documento td ON td.tipo_documento_id = r.tipo_documento_id
      JOIN padron.persona p ON p.persona_id = t.titular_id
      JOIN LATERAL (
           SELECT d.documento_id, d.storage_key, d.sha256, d.mime, d.bytes, d.subido_en, d.fecha_vigencia
             FROM tramites.documento d
             JOIN tramites.tramite a ON a.tramite_id = d.tramite_id
             JOIN tramites.tramite_predio ap ON ap.tramite_id = a.tramite_id AND ap.predio_id = NEW.predio_id
            WHERE a.tramite_id <> t.tramite_id
              AND a.solicitante_id = t.solicitante_id AND a.titular_id = t.titular_id
              AND d.tipo_documento_id = r.tipo_documento_id
              AND d.estado IN ('aprobado_automatico', 'aprobado_manual')
              AND (d.fecha_vigencia IS NULL OR d.fecha_vigencia >= (now() AT TIME ZONE 'America/Mexico_City')::date)
            ORDER BY d.documento_id DESC
            LIMIT 1
      ) o ON true
     WHERE t.tramite_id = NEW.tramite_id
       AND t.solicitante_id = seguridad.usuario_actual() AND NOT t.de_oficio
       AND td.clave IN ('ESCRITURA', 'CROQUIS') AND NOT td.consulta_sistema
       AND (r.tipo_persona IS NULL OR r.tipo_persona = p.tipo_persona)
       AND (r.motivos IS NULL OR coalesce(t.motivo_cambio, 'compra') = ANY (r.motivos))
       -- Uno por requisito, aunque el trámite tenga varios predios.
       AND NOT EXISTS (SELECT 1 FROM tramites.documento x WHERE x.tramite_id = t.tramite_id AND x.tipo_documento_id = r.tipo_documento_id);
    RETURN NULL;
END $$;

CREATE TRIGGER reutilizar_documentos_del_predio AFTER INSERT ON tramites.tramite_predio
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_reutilizar_documentos_del_predio();
