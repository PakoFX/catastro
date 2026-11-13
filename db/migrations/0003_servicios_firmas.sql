-- =====================================================================
-- Migración 002 · Recibos de servicios por vivienda + documentos firmados con QR
-- Se aplica después de schema.sql y views.sql.
-- =====================================================================

-- ---------------------------------------------------------------------
-- A) SERVICIOS DE LA VIVIENDA: luz, agua y predial en un solo lugar
--    CFE y CMAS no ofrecen API pública: los recibos entran por
--    (1) archivo de intercambio bajo convenio, (2) el ciudadano sube su
--    recibo, o (3) un proveedor simulado en desarrollo. El origen queda
--    registrado en cada recibo.
-- ---------------------------------------------------------------------
CREATE TYPE catalogo.tipo_servicio  AS ENUM ('luz', 'agua', 'predial');
CREATE TYPE catalogo.origen_recibo  AS ENUM ('convenio_archivo', 'carga_ciudadano', 'captura_ventanilla', 'proveedor_simulado', 'padron_predial');
CREATE TYPE catalogo.estado_recibo  AS ENUM ('pendiente', 'pagado', 'vencido', 'en_aclaracion');

CREATE TABLE catalogo.proveedor_servicio (
    proveedor_id  smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    clave         text NOT NULL UNIQUE,                 -- 'CFE', 'CMAS', 'TESORERIA'
    nombre        text NOT NULL,
    servicio      catalogo.tipo_servicio NOT NULL,
    unidad        text,                                 -- 'kWh', 'm³'; NULL para predial
    formato_cuenta text NOT NULL,                       -- regex del número de servicio / cuenta
    activo        boolean NOT NULL DEFAULT true
);

-- Contrato o cuenta de servicio ligada a un predio (una vivienda puede tener varios medidores)
CREATE TABLE padron.contrato_servicio (
    contrato_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id       bigint NOT NULL REFERENCES cartografia.predio,
    proveedor_id    smallint NOT NULL REFERENCES catalogo.proveedor_servicio,
    numero_cuenta   text NOT NULL,                      -- número de servicio CFE, cuenta CMAS
    titular_nombre  text,                               -- como aparece en el recibo
    vigencia        daterange NOT NULL DEFAULT daterange(current_date, NULL),
    verificado_en   timestamptz,                        -- coincidencia con el recibo/convenio
    vinculado_por   bigint REFERENCES seguridad.usuario,
    EXCLUDE USING gist (proveedor_id WITH =, numero_cuenta WITH =, vigencia WITH &&)
);
CREATE INDEX contrato_predio_ix ON padron.contrato_servicio (predio_id) WHERE upper_inf(vigencia);

CREATE TABLE auditoria.lote_carga (                     -- cada archivo de intercambio importado
    lote_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    proveedor_id smallint NOT NULL REFERENCES catalogo.proveedor_servicio,
    archivo_sha256 bytea NOT NULL UNIQUE,               -- el mismo archivo no se carga dos veces
    registros    integer NOT NULL,
    rechazados   integer NOT NULL DEFAULT 0,
    cargado_por  bigint NOT NULL REFERENCES seguridad.usuario,
    cargado_en   timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE padron.recibo_servicio (
    recibo_servicio_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    contrato_id   bigint NOT NULL REFERENCES padron.contrato_servicio,
    periodo       daterange NOT NULL,                   -- periodo facturado
    fecha_emision date NOT NULL,
    fecha_limite  date NOT NULL,
    consumo       numeric(12,2),                        -- kWh o m³
    importe       numeric(12,2) NOT NULL CHECK (importe >= 0),
    estado        catalogo.estado_recibo NOT NULL DEFAULT 'pendiente',
    pagado_en     date,
    origen        catalogo.origen_recibo NOT NULL,
    lote_id       bigint REFERENCES auditoria.lote_carga,
    archivo_key   text,                                 -- PDF del recibo en S3, si se subió
    archivo_sha256 bytea,
    creado_en     timestamptz NOT NULL DEFAULT now(),
    EXCLUDE USING gist (contrato_id WITH =, periodo WITH &&),   -- un recibo por periodo y contrato
    CONSTRAINT pagado_con_fecha CHECK (estado <> 'pagado' OR pagado_en IS NOT NULL),
    CONSTRAINT lote_si_convenio CHECK (origen <> 'convenio_archivo' OR lote_id IS NOT NULL),
    CONSTRAINT archivo_si_carga CHECK (origen <> 'carga_ciudadano' OR (archivo_key IS NOT NULL AND archivo_sha256 IS NOT NULL)),
    CONSTRAINT limite_despues CHECK (fecha_limite >= fecha_emision)
);
CREATE INDEX recibo_servicio_contrato_ix ON padron.recibo_servicio (contrato_id, fecha_emision DESC);

-- Vista unificada para la pantalla "Recibos de mi vivienda": luz, agua y predial juntos.
-- security_invoker: el RLS de predio decide qué filas ve cada quien.
CREATE VIEW padron.v_recibos_predio WITH (security_invoker = true) AS
SELECT p.predio_id, ps.servicio, ps.nombre AS proveedor, c.numero_cuenta,
       r.periodo, r.fecha_emision, r.fecha_limite, r.consumo, ps.unidad,
       r.importe, r.estado::text AS estado, r.pagado_en, r.origen::text AS origen,
       r.archivo_key
FROM padron.recibo_servicio r
JOIN padron.contrato_servicio c   ON c.contrato_id = r.contrato_id
JOIN catalogo.proveedor_servicio ps ON ps.proveedor_id = c.proveedor_id
JOIN cartografia.predio p         ON p.predio_id = c.predio_id
UNION ALL
SELECT h.predio_id, 'predial'::catalogo.tipo_servicio, 'Tesorería municipal', p.clave_catastral,
       daterange(make_date(h.ejercicio, h.periodo * 2 - 1, 1),
                 (make_date(h.ejercicio, h.periodo * 2 - 1, 1) + interval '2 months')::date),
       make_date(h.ejercicio, h.periodo * 2 - 1, 1),
       (make_date(h.ejercicio, h.periodo * 2 - 1, 1) + interval '2 months' - interval '1 day')::date,
       NULL, NULL,
       h.importe_base + h.recargos - h.descuentos,
       CASE WHEN h.saldo <= 0 THEN 'pagado' ELSE 'pendiente' END,
       h.fecha_pago, 'padron_predial', NULL
FROM padron.historial_predial h
JOIN cartografia.predio p ON p.predio_id = h.predio_id;

-- ---------------------------------------------------------------------
-- B) DOCUMENTOS EMITIDOS FIRMADOS, CON QR Y VIGENCIA
--    Un registro por documento (cédula, constancia, recibo, orden de pago,
--    acuse). Guarda el hash del PDF, la firma Ed25519 sobre una carga
--    canónica, la llave usada y la vigencia. El QR lleva
--    https://<dominio>/v/<uuid>?s=<firma base64url corta>.
--    La llave privada NUNCA está en la base: vive en el KMS/HSM; aquí solo
--    la pública, para verificar.
-- ---------------------------------------------------------------------
CREATE TYPE catalogo.tipo_documento_emitido AS ENUM ('cedula', 'no_adeudo', 'recibo_oficial', 'orden_pago', 'acuse');

CREATE TABLE seguridad.llave_firma (
    llave_id      smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    kid           text NOT NULL UNIQUE,                 -- identificador que viaja en el QR
    algoritmo     text NOT NULL DEFAULT 'Ed25519' CHECK (algoritmo IN ('Ed25519', 'ECDSA-P256')),
    clave_publica bytea NOT NULL,
    huella_sha256 bytea NOT NULL UNIQUE,
    titular_id    bigint NOT NULL REFERENCES seguridad.usuario,   -- quien firma con ella (Director)
    certificado_efirma bytea,                          -- .cer del SAT si se usa e.firma (opcional)
    vigencia      tstzrange NOT NULL,
    revocada_en   timestamptz,
    motivo_revocacion text,
    CONSTRAINT revocacion_con_motivo CHECK (revocada_en IS NULL OR motivo_revocacion IS NOT NULL)
);

CREATE TABLE tramites.documento_emitido (
    documento_emitido_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    uuid_publico   uuid NOT NULL DEFAULT gen_random_uuid() UNIQUE,   -- va en el QR
    tipo           catalogo.tipo_documento_emitido NOT NULL,
    folio          text NOT NULL UNIQUE,
    tramite_id     bigint REFERENCES tramites.tramite,
    predio_id      bigint REFERENCES cartografia.predio,
    pdf_storage_key text NOT NULL,
    pdf_sha256     bytea NOT NULL,
    carga_firmada  jsonb NOT NULL,                      -- {tipo, folio, clave, sha256, vigente_hasta, kid}
    firma          bytea NOT NULL,                      -- firma sobre la carga canónica
    llave_id       smallint NOT NULL REFERENCES seguridad.llave_firma,
    firmado_por    bigint NOT NULL REFERENCES seguridad.usuario,
    emitido_en     timestamptz NOT NULL DEFAULT now(),
    vigente_hasta  date,                                -- NULL = sin vencimiento (recibo, acuse)
    sustituye_a    bigint UNIQUE REFERENCES tramites.documento_emitido,
    estado         catalogo.estado_emitido NOT NULL DEFAULT 'vigente',
    cancelado_en   timestamptz,
    motivo_cancelacion text,
    CONSTRAINT vigencia_por_tipo CHECK (
        (tipo = 'cedula'    AND vigente_hasta = (emitido_en AT TIME ZONE 'America/Mexico_City')::date + 90) OR
        (tipo = 'no_adeudo' AND vigente_hasta = (emitido_en AT TIME ZONE 'America/Mexico_City')::date + 60) OR
        (tipo IN ('recibo_oficial', 'acuse') AND vigente_hasta IS NULL) OR
        (tipo = 'orden_pago' AND vigente_hasta IS NOT NULL)),
    CONSTRAINT cancelacion_justificada CHECK (estado <> 'cancelado' OR (cancelado_en IS NOT NULL AND motivo_cancelacion IS NOT NULL))
);
CREATE INDEX documento_emitido_predio_ix ON tramites.documento_emitido (predio_id, tipo) WHERE estado = 'vigente';
CREATE UNIQUE INDEX documento_una_vigente ON tramites.documento_emitido (predio_id, tipo)
    WHERE estado = 'vigente' AND tipo IN ('cedula', 'no_adeudo');

-- Las tablas de cada documento apuntan a su registro firmado
ALTER TABLE tramites.cedula_catastral     ADD COLUMN documento_emitido_id bigint UNIQUE REFERENCES tramites.documento_emitido;
ALTER TABLE tramites.constancia_no_adeudo ADD COLUMN documento_emitido_id bigint UNIQUE REFERENCES tramites.documento_emitido;
ALTER TABLE pagos.recibo_oficial          ADD COLUMN documento_emitido_id bigint UNIQUE REFERENCES tramites.documento_emitido;
ALTER TABLE pagos.orden_pago              ADD COLUMN documento_emitido_id bigint UNIQUE REFERENCES tramites.documento_emitido;

-- Cada escaneo del QR queda registrado (auditoría y límite de abuso)
CREATE TABLE auditoria.verificacion_qr (
    verificacion_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    documento_emitido_id bigint REFERENCES tramites.documento_emitido,   -- NULL = folio inexistente
    uuid_consultado uuid,
    firma_valida    boolean,
    resultado       text NOT NULL CHECK (resultado IN ('vigente', 'vencido', 'sustituido', 'cancelado', 'firma_invalida', 'no_existe')),
    ip_hash         bytea,                              -- sha256(ip + sal diaria): no se guarda la IP
    consultado_en   timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX verificacion_doc_ix ON auditoria.verificacion_qr (documento_emitido_id, consultado_en DESC);

-- Reglas de firma: llave vigente, no revocada, del mismo titular; cédula y no adeudo solo los firma un Director
CREATE FUNCTION tramites.fn_validar_firma() RETURNS trigger LANGUAGE plpgsql AS $$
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
    SELECT r.clave INTO v_rol FROM seguridad.usuario u JOIN seguridad.rol r USING (rol_id) WHERE u.usuario_id = NEW.firmado_por;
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

CREATE TRIGGER documento_emitido_firma BEFORE INSERT ON tramites.documento_emitido
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_validar_firma();

-- Inmutable: solo cambian estado y los datos de cancelación
CREATE FUNCTION tramites.fn_documento_inmutable() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Los documentos emitidos no se borran' USING ERRCODE = 'P0005';
    END IF;
    IF (to_jsonb(NEW) - 'estado' - 'cancelado_en' - 'motivo_cancelacion') IS DISTINCT FROM
       (to_jsonb(OLD) - 'estado' - 'cancelado_en' - 'motivo_cancelacion') THEN
        RAISE EXCEPTION 'Documento firmado inmutable; emite uno nuevo' USING ERRCODE = 'P0005';
    END IF;
    IF OLD.estado <> 'vigente' THEN
        RAISE EXCEPTION 'Estado terminal %', OLD.estado USING ERRCODE = 'P0005';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER documento_emitido_inmutable BEFORE UPDATE OR DELETE ON tramites.documento_emitido
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_documento_inmutable();

CREATE TRIGGER aud_documento_emitido AFTER INSERT OR UPDATE ON tramites.documento_emitido
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('documento_emitido_id');
CREATE TRIGGER aud_llave_firma AFTER INSERT OR UPDATE ON seguridad.llave_firma
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('llave_id');

-- Estado efectivo: un documento vigente cuya fecha ya pasó se reporta vencido aunque el job no haya corrido
CREATE FUNCTION tramites.estado_efectivo(d tramites.documento_emitido) RETURNS text LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN d.estado = 'vigente' AND d.vigente_hasta IS NOT NULL
                     AND d.vigente_hasta < (now() AT TIME ZONE 'America/Mexico_City')::date
                THEN 'vencido' ELSE d.estado::text END
$$;

-- El verificador público ahora lee del registro firmado (reemplaza la versión de views.sql)
DROP VIEW tramites.v_verificador_publico;
CREATE VIEW tramites.v_verificador_publico WITH (security_barrier = true) AS
SELECT d.uuid_publico, d.tipo::text AS tipo, d.folio, p.clave_catastral,
       tramites.estado_efectivo(d) AS estado, d.emitido_en, d.vigente_hasta,
       l.kid, l.algoritmo, l.clave_publica, d.carga_firmada, d.firma
FROM tramites.documento_emitido d
JOIN seguridad.llave_firma l USING (llave_id)
LEFT JOIN cartografia.predio p ON p.predio_id = d.predio_id;
