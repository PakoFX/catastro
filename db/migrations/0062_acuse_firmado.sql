-- RF-TRA-03: el acuse de recibo de la solicitud es un documento firmado más: tipo 'acuse' en
-- tramites.documento_emitido, sin vencimiento (RF-44), con su QR en el verificador público (RF-45).
-- tramites.acuse_solicitud (0001) apunta a ese documento; su `sello` guarda la firma Ed25519 en base64url.
ALTER TABLE tramites.acuse_solicitud
    ADD COLUMN documento_emitido_id bigint UNIQUE REFERENCES tramites.documento_emitido;

-- Un solo acuse por trámite, aunque el worker reintente.
CREATE UNIQUE INDEX documento_un_acuse ON tramites.documento_emitido (tramite_id) WHERE tipo = 'acuse';
