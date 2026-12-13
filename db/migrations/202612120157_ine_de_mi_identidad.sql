-- RF-DOC-03: el trámite propio puede usar el archivo que el titular ya envió en Mi identidad.
-- Cada expediente conserva su metadata y revisión. El archivo compartido se conserva mientras alguna fila lo use.
ALTER TABLE tramites.documento
    ADD COLUMN de_mi_identidad boolean NOT NULL DEFAULT false,
    DROP CONSTRAINT documento_storage_key_key;

CREATE UNIQUE INDEX documento_storage_key_propio_uq
    ON tramites.documento (storage_key) WHERE NOT de_mi_identidad;
CREATE INDEX documento_storage_key_identidad_ix
    ON tramites.documento (storage_key) WHERE de_mi_identidad;

CREATE OR REPLACE FUNCTION tramites.fn_guardar_requisitos() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
BEGIN
    INSERT INTO tramites.requisito_del_tramite (tramite_id, tipo_documento_id, tipo_persona, obligatorio, condicion, motivos)
    SELECT NEW.tramite_id, r.tipo_documento_id, r.tipo_persona, r.obligatorio, r.condicion, r.motivos
      FROM catalogo.requisito_tramite r WHERE r.tipo_tramite = NEW.tipo;

    IF NEW.solicitante_id = seguridad.usuario_actual() AND NOT NEW.de_oficio THEN
        INSERT INTO tramites.documento (tramite_id, tipo_documento_id, storage_key, sha256, mime, bytes, subido_en, de_mi_identidad)
        SELECT NEW.tramite_id, r.tipo_documento_id, ine.storage_key, ine.sha256, ine.mime, ine.bytes, ine.subido_en, true
          FROM tramites.requisito_del_tramite r
          JOIN catalogo.tipo_documento td USING (tipo_documento_id)
          JOIN seguridad.usuario u ON u.usuario_id = NEW.solicitante_id AND u.persona_id = NEW.titular_id
          JOIN padron.persona p ON p.persona_id = u.persona_id AND p.tipo_persona = 'fisica'
          JOIN seguridad.rol rol ON rol.rol_id = u.rol_id AND rol.base = 'CIU'
          JOIN seguridad.validacion_identidad v ON v.usuario_id = u.usuario_id AND v.estado IN ('validada', 'por_revisar')
          JOIN LATERAL (
               SELECT d.storage_key, d.sha256, d.mime, d.bytes, d.subido_en
                 FROM seguridad.documento_identidad d
                WHERE d.usuario_id = u.usuario_id AND d.clave = 'INE'
                ORDER BY d.documento_id DESC
                LIMIT 1 FOR SHARE OF d
          ) ine ON true
         WHERE r.tramite_id = NEW.tramite_id
           AND td.clave = 'INE' AND NOT td.consulta_sistema
           AND (r.tipo_persona IS NULL OR r.tipo_persona = p.tipo_persona)
           AND (r.motivos IS NULL OR coalesce(NEW.motivo_cambio, 'compra') = ANY (r.motivos));
    END IF;
    RETURN NULL;
END $$;
