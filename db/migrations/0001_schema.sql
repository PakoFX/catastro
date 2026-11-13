-- =====================================================================
-- Sistema de Catastro Municipal de Coatzacoalcos
-- Esquema PostgreSQL 17 + PostGIS 3.5  ·  v0.1 (ERS, 12 nov 2026)
--
-- Convenciones
--   * Esquemas por dominio: catalogo, cartografia, padron, tramites,
--     pagos, seguridad, auditoria.
--   * PK: bigint generated always as identity. Para lo que sale al
--     público (QR, enlaces) se usa uuid v7 aparte (uuidv7()), nunca la PK.
--   * Geometrías en SRID 4326 (WGS84). Áreas en 32615 (UTM 15N).
--   * Nada se borra: estados + vigencias. DELETE revocado en tablas
--     de negocio.
--   * Timestamps en timestamptz; fechas legales en date.
-- =====================================================================

CREATE EXTENSION IF NOT EXISTS postgis;
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE EXTENSION IF NOT EXISTS pgcrypto;
CREATE EXTENSION IF NOT EXISTS citext;

-- UUID v7 (RFC 9562): ordenable por tiempo, mejor localidad en índices que v4.
-- PostgreSQL 17 no trae uuidv7() (llega en 18); esta función la sustituye y
-- se puede borrar al subir a PG18. Todo uuid del esquema usa este DEFAULT.
CREATE FUNCTION public.uuidv7() RETURNS uuid LANGUAGE sql VOLATILE PARALLEL SAFE AS $$
    -- 48 bits de milisegundos Unix + versión 7 + variante RFC sobre 80 bits aleatorios
    SELECT encode(
        set_bit(set_bit(
            overlay(uuid_send(gen_random_uuid())
                    PLACING substring(int8send(floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint) FROM 3)
                    FROM 1 FOR 6),
            52, 1), 53, 1), 'hex')::uuid;
$$;

CREATE SCHEMA IF NOT EXISTS catalogo;
CREATE SCHEMA IF NOT EXISTS cartografia;
CREATE SCHEMA IF NOT EXISTS padron;
CREATE SCHEMA IF NOT EXISTS tramites;
CREATE SCHEMA IF NOT EXISTS pagos;
CREATE SCHEMA IF NOT EXISTS seguridad;
CREATE SCHEMA IF NOT EXISTS auditoria;

-- ---------------------------------------------------------------------
-- Tipos enumerados (estados con máquina de estados en la sección 8)
-- ---------------------------------------------------------------------
CREATE TYPE catalogo.tipo_persona      AS ENUM ('fisica', 'moral');
CREATE TYPE catalogo.tipo_predio       AS ENUM ('urbano', 'suburbano', 'rural');
CREATE TYPE catalogo.uso_predio        AS ENUM ('habitacional', 'comercial', 'industrial', 'indefinido');
CREATE TYPE catalogo.estado_fisico     AS ENUM ('baldio', 'construido', 'en_construccion', 'precaria');
CREATE TYPE catalogo.tipo_suelo        AS ENUM ('temporal', 'riego', 'humedad', 'arido', 'pantanoso');
CREATE TYPE catalogo.tipo_registro     AS ENUM ('privado', 'dominio_publico_municipal', 'ejido', 'institucion');
CREATE TYPE catalogo.tipo_zona         AS ENUM ('urbana', 'suburbana', 'rural');
CREATE TYPE catalogo.estado_predio     AS ENUM ('en_tramite', 'activo', 'en_controversia', 'baja');
CREATE TYPE catalogo.tipo_vinculo      AS ENUM ('propietario', 'copropietario', 'poseedor');
CREATE TYPE catalogo.tipo_tramite      AS ENUM ('cedula', 'no_adeudo', 'alta', 'cambio_propietario',
                                                 'fusion', 'subdivision', 'baja', 'cambio_zona');
CREATE TYPE catalogo.estado_tramite    AS ENUM ('recibido', 'en_revision', 'observaciones', 'por_pagar',
                                                 'pagado', 'por_autorizar', 'emitido', 'rechazado',
                                                 'vencido', 'cancelado');
CREATE TYPE catalogo.estado_documento  AS ENUM ('pendiente', 'validando', 'aprobado_automatico',
                                                 'en_revision_manual', 'aprobado_manual', 'rechazado', 'vencido');
CREATE TYPE catalogo.aplica_a          AS ENUM ('ambas', 'fisica', 'moral');
CREATE TYPE catalogo.metodo_pago       AS ENUM ('card', 'bank_account', 'store');   -- nombres de Openpay
CREATE TYPE catalogo.estado_orden_pago AS ENUM ('pendiente', 'pagada', 'expirada', 'cancelada');
CREATE TYPE catalogo.estado_pago       AS ENUM ('in_progress', 'charge_pending', 'completed', 'failed', 'cancelled', 'refunded');
CREATE TYPE catalogo.estado_emitido    AS ENUM ('vigente', 'vencido', 'sustituido', 'cancelado');
CREATE TYPE catalogo.estado_ot         AS ENUM ('abierta', 'en_trazo', 'por_autorizar', 'cerrada', 'cancelada');
CREATE TYPE catalogo.movimiento        AS ENUM ('alta', 'cambio_propietario', 'fusion', 'subdivision',
                                                 'baja', 'cambio_zona', 'actualizacion');
CREATE TYPE catalogo.servicio          AS ENUM ('energia_electrica', 'alumbrado_publico', 'agua_potable',
                                                 'drenaje_sanitario', 'pavimento', 'banquetas_guarniciones',
                                                 'recoleccion_residuos', 'transporte_publico', 'internet_telefonia');
CREATE TYPE catalogo.estado_usuario    AS ENUM ('pendiente', 'verificada', 'bloqueada', 'baja');

-- ---------------------------------------------------------------------
-- CATÁLOGOS
-- ---------------------------------------------------------------------
CREATE TABLE catalogo.tipologia_construccion (
    tipologia_id   smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    clave          text NOT NULL UNIQUE,
    descripcion    text NOT NULL
);

CREATE TABLE catalogo.valor_construccion (            -- valor unitario por tipología
    valor_id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipologia_id   smallint NOT NULL REFERENCES catalogo.tipologia_construccion,
    valor_m2       numeric(12,2) NOT NULL CHECK (valor_m2 > 0),
    vigencia       daterange NOT NULL,
    EXCLUDE USING gist (tipologia_id WITH =, vigencia WITH &&)
);

CREATE TABLE catalogo.coeficiente (                   -- méritos / deméritos
    coeficiente_id smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    causa          text NOT NULL,       -- frente, profundidad, esquina, conservacion...
    aplica_a       text NOT NULL CHECK (aplica_a IN ('terreno', 'construccion')),
    clave          text NOT NULL,
    factor         numeric(5,4) NOT NULL CHECK (factor > 0 AND factor <= 2),
    UNIQUE (causa, clave)
);

CREATE TABLE catalogo.tipo_documento (
    tipo_documento_id smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    clave             text NOT NULL UNIQUE,            -- 'INE', 'ESCRITURA', 'PREDIAL'...
    nombre            text NOT NULL,
    aplica_a          catalogo.aplica_a NOT NULL,
    requiere_ambos_lados boolean NOT NULL DEFAULT false,
    validador         text,                            -- adaptador que lo valida; NULL = solo manual
    vigencia_dias     integer                          -- antigüedad máxima aceptada
);

CREATE TABLE catalogo.requisito_tramite (
    tipo_tramite      catalogo.tipo_tramite NOT NULL,
    tipo_documento_id smallint NOT NULL REFERENCES catalogo.tipo_documento,
    tipo_persona      catalogo.tipo_persona,           -- NULL = ambas
    obligatorio       boolean NOT NULL DEFAULT true,
    condicion         text,                            -- p. ej. 'solo si no es el propietario'
    PRIMARY KEY (tipo_tramite, tipo_documento_id)
);

CREATE TABLE catalogo.tarifa (
    tarifa_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo_tramite  catalogo.tipo_tramite NOT NULL,
    concepto      text NOT NULL,
    monto         numeric(12,2) NOT NULL CHECK (monto >= 0),
    unidad_cobro  text NOT NULL DEFAULT 'MXN',         -- o 'UMA'
    vigencia      daterange NOT NULL,
    EXCLUDE USING gist (tipo_tramite WITH =, concepto WITH =, vigencia WITH &&)
);

CREATE TABLE catalogo.dia_inhabil (                    -- para plazos de 15 días hábiles
    fecha   date PRIMARY KEY,
    motivo  text NOT NULL
);

-- ---------------------------------------------------------------------
-- CARTOGRAFÍA
-- ---------------------------------------------------------------------
CREATE TABLE cartografia.municipio (
    municipio_id  char(3) PRIMARY KEY,                 -- '040'
    nombre        text NOT NULL,
    geom          geometry(MultiPolygon, 4326) NOT NULL CHECK (ST_IsValid(geom))
);

CREATE TABLE cartografia.localidad (
    localidad_id  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    municipio_id  char(3) NOT NULL REFERENCES cartografia.municipio,
    clave         char(4) NOT NULL,
    nombre        text NOT NULL,
    UNIQUE (municipio_id, clave)
);

CREATE TABLE cartografia.region (
    region_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    zona          char(2) NOT NULL CHECK (zona ~ '^\d{2}$'),
    numero        char(2) NOT NULL CHECK (numero ~ '^\d{2}$'),
    nombre        text,
    tipo_zona     catalogo.tipo_zona NOT NULL,
    geom          geometry(MultiPolygon, 4326) NOT NULL CHECK (ST_IsValid(geom)),
    vigencia      daterange NOT NULL DEFAULT daterange(current_date, NULL),
    UNIQUE (zona, numero)
);

CREATE TABLE cartografia.manzana (
    manzana_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    region_id     bigint NOT NULL REFERENCES cartografia.region,
    numero        char(3) NOT NULL CHECK (numero ~ '^\d{3}$'),
    geom          geometry(MultiPolygon, 4326) NOT NULL CHECK (ST_IsValid(geom)),
    UNIQUE (region_id, numero)
);

CREATE TABLE cartografia.colonia (
    colonia_id        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nombre            text NOT NULL,
    tipo_asentamiento text NOT NULL,
    codigo_postal     char(5) NOT NULL CHECK (codigo_postal ~ '^\d{5}$'),
    geom              geometry(MultiPolygon, 4326) NOT NULL CHECK (ST_IsValid(geom))
);

CREATE TABLE cartografia.calle (
    calle_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    codigo_calle  text NOT NULL UNIQUE,
    tipo_vialidad text NOT NULL,
    nombre        text NOT NULL
);

CREATE TABLE cartografia.tramo_calle (
    tramo_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    calle_id      bigint NOT NULL REFERENCES cartografia.calle,
    colonia_id    bigint REFERENCES cartografia.colonia,
    geom          geometry(LineString, 4326) NOT NULL CHECK (ST_IsValid(geom))
);

CREATE TABLE cartografia.valor_suelo (                 -- valor unitario por tramo, con vigencia
    valor_suelo_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramo_id       bigint NOT NULL REFERENCES cartografia.tramo_calle,
    valor_m2       numeric(12,2) NOT NULL CHECK (valor_m2 > 0),
    vigencia       daterange NOT NULL,
    autorizado     boolean NOT NULL DEFAULT false,      -- sin autorizar => valor provisional
    EXCLUDE USING gist (tramo_id WITH =, vigencia WITH &&)
);

CREATE TABLE cartografia.servicio_tramo (
    tramo_id      bigint NOT NULL REFERENCES cartografia.tramo_calle,
    servicio      catalogo.servicio NOT NULL,
    disponible    boolean NOT NULL,
    fecha         date NOT NULL,
    PRIMARY KEY (tramo_id, servicio, fecha)
);

-- Predio: componentes de la clave + clave de 22 caracteres generada.
-- Longitudes de localidad, lote, nivel y depto son SUPUESTAS hasta confirmar
-- con el ingeniero (2+3+4+2+3+3+2+2+1 = 22).
CREATE TABLE cartografia.predio (
    predio_id        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    uuid_publico     uuid NOT NULL DEFAULT uuidv7() UNIQUE,
    manzana_id       bigint REFERENCES cartografia.manzana,
    colonia_id       bigint REFERENCES cartografia.colonia,
    tramo_frente_id  bigint REFERENCES cartografia.tramo_calle,   -- calle que toca su frente
    zona             char(2),
    municipio        char(3) NOT NULL DEFAULT '040',
    localidad        char(4),
    region           char(2),
    manzana          char(3),
    lote             char(3),
    nivel            char(2) NOT NULL DEFAULT '00',
    departamento     char(2) NOT NULL DEFAULT '00',
    digito_verificador char(1),
    clave_catastral  char(22) GENERATED ALWAYS AS
        (zona || municipio || localidad || region || manzana || lote || nivel || departamento || digito_verificador) STORED,
    numero_postal    text,
    tipo_predio      catalogo.tipo_predio NOT NULL,
    uso              catalogo.uso_predio NOT NULL DEFAULT 'indefinido',
    estado_fisico    catalogo.estado_fisico,
    tipo_suelo       catalogo.tipo_suelo,
    tipo_registro    catalogo.tipo_registro NOT NULL DEFAULT 'privado',
    superficie_m2    numeric(14,2) NOT NULL CHECK (superficie_m2 > 0),  -- superficie legal (documento)
    superficie_calc_m2 numeric(14,2),                                    -- calculada en UTM 15N por trigger
    geom             geometry(MultiPolygon, 4326) CHECK (geom IS NULL OR ST_IsValid(geom)),
    estado           catalogo.estado_predio NOT NULL DEFAULT 'en_tramite',
    exento           boolean GENERATED ALWAYS AS (tipo_registro <> 'privado') STORED,
    fecha_alta       date,
    creado_en        timestamptz NOT NULL DEFAULT now(),
    actualizado_en   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT clave_unica UNIQUE (clave_catastral),
    CONSTRAINT clave_formato CHECK (clave_catastral IS NULL OR clave_catastral ~ '^\d{22}$'),
    CONSTRAINT activo_tiene_clave CHECK (estado = 'en_tramite' OR (clave_catastral IS NOT NULL AND geom IS NOT NULL)),
    CONSTRAINT suelo_solo_rural CHECK (tipo_suelo IS NULL OR tipo_predio = 'rural'),
    CONSTRAINT fisico_no_rural CHECK (estado_fisico IS NULL OR tipo_predio <> 'rural')
);

-- Historial de geometrías: cada cambio de trazo deja la versión anterior
CREATE TABLE cartografia.predio_geom_hist (
    hist_id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id     bigint NOT NULL REFERENCES cartografia.predio,
    geom          geometry(MultiPolygon, 4326) NOT NULL,
    vigencia      tstzrange NOT NULL,
    ot_id         bigint,                                 -- FK diferida más abajo
    EXCLUDE USING gist (predio_id WITH =, vigencia WITH &&)
);

CREATE TABLE cartografia.construccion (
    construccion_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id           bigint NOT NULL REFERENCES cartografia.predio,
    tipologia_id        smallint NOT NULL REFERENCES catalogo.tipologia_construccion,
    estado_conservacion text NOT NULL,     -- E (catálogo pendiente)
    terminacion_obra    text NOT NULL,     -- T (catálogo pendiente)
    anio_construccion   smallint NOT NULL CHECK (anio_construccion BETWEEN 1800 AND 2100),
    area_m2             numeric(12,2) NOT NULL CHECK (area_m2 > 0),
    niveles             smallint NOT NULL DEFAULT 1 CHECK (niveles > 0),
    geom                geometry(MultiPolygon, 4326) CHECK (geom IS NULL OR ST_IsValid(geom)),
    vigente             boolean NOT NULL DEFAULT true
);

CREATE TABLE cartografia.predio_coeficiente (           -- causas de mérito/demérito del terreno
    predio_id      bigint NOT NULL REFERENCES cartografia.predio,
    coeficiente_id smallint NOT NULL REFERENCES catalogo.coeficiente,
    PRIMARY KEY (predio_id, coeficiente_id)
);

-- ---------------------------------------------------------------------
-- PADRÓN (personas, propiedad, notarías)
-- ---------------------------------------------------------------------
CREATE TABLE padron.persona (
    persona_id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo_persona     catalogo.tipo_persona NOT NULL,
    nombres          text,
    apellido_paterno text,
    apellido_materno text,
    razon_social     text,
    curp             char(18) UNIQUE CHECK (curp ~ '^[A-Z][AEIOUX][A-Z]{2}\d{6}[HMX][A-Z]{5}[A-Z0-9]\d$'),
    rfc              varchar(13) UNIQUE CHECK (rfc ~ '^[A-Z&Ñ]{3,4}\d{6}[A-Z0-9]{3}$'),
    curp_verificada_en timestamptz,          -- respuesta positiva de RENAPO vía proveedor
    representante_id bigint REFERENCES padron.persona,  -- persona moral -> representante legal
    creado_en        timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fisica_ok CHECK (tipo_persona <> 'fisica' OR (nombres IS NOT NULL AND apellido_paterno IS NOT NULL AND curp IS NOT NULL)),
    CONSTRAINT moral_ok  CHECK (tipo_persona <> 'moral'  OR (razon_social IS NOT NULL AND length(rfc) = 12 AND representante_id IS NOT NULL))
);

CREATE TABLE padron.propietario_predio (
    vinculo_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    persona_id     bigint NOT NULL REFERENCES padron.persona,
    predio_id      bigint NOT NULL REFERENCES cartografia.predio,
    tipo_vinculo   catalogo.tipo_vinculo NOT NULL,
    porcentaje     numeric(5,2) NOT NULL CHECK (porcentaje > 0 AND porcentaje <= 100),
    vigencia       daterange NOT NULL DEFAULT daterange(current_date, NULL),
    tramite_id     bigint,                                -- trámite que originó el vínculo
    EXCLUDE USING gist (persona_id WITH =, predio_id WITH =, vigencia WITH &&)
);

CREATE TABLE padron.notaria (
    notaria_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero         integer NOT NULL,
    entidad        text NOT NULL DEFAULT 'Veracruz',
    titular_id     bigint NOT NULL REFERENCES padron.persona,
    UNIQUE (entidad, numero)
);

CREATE TABLE padron.instrumento_publico (
    instrumento_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    notaria_id     bigint NOT NULL REFERENCES padron.notaria,
    numero         text NOT NULL,
    volumen        text,
    fecha          date NOT NULL,
    UNIQUE (notaria_id, numero)
);

CREATE TABLE padron.instrumento_predio (                 -- alcance de visibilidad de la notaría
    instrumento_id bigint NOT NULL REFERENCES padron.instrumento_publico,
    predio_id      bigint NOT NULL REFERENCES cartografia.predio,
    PRIMARY KEY (instrumento_id, predio_id)
);

CREATE TABLE padron.historial_predial (                  -- solo lectura, cargado de Tesorería
    historial_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id      bigint NOT NULL REFERENCES cartografia.predio,
    ejercicio      smallint NOT NULL,
    periodo        smallint NOT NULL CHECK (periodo BETWEEN 1 AND 6),   -- bimestre
    folio_recibo   text,                                   -- dato que solo el dueño conoce (RF-VIN-02)
    importe_base   numeric(12,2) NOT NULL,
    recargos       numeric(12,2) NOT NULL DEFAULT 0,
    descuentos     numeric(12,2) NOT NULL DEFAULT 0,
    pagado         numeric(12,2) NOT NULL DEFAULT 0,
    saldo          numeric(12,2) GENERATED ALWAYS AS (importe_base + recargos - descuentos - pagado) STORED,
    fecha_pago     date,
    UNIQUE (predio_id, ejercicio, periodo)
);

-- ---------------------------------------------------------------------
-- SEGURIDAD
-- ---------------------------------------------------------------------
CREATE TABLE seguridad.rol (
    rol_id       smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    clave        char(3) NOT NULL UNIQUE CHECK (clave IN ('CIU','NOT','VEN','EDI','DIR','CAJ','ANA','ADM')),
    nombre       text NOT NULL,
    descripcion  text
);

CREATE TABLE seguridad.permiso (
    permiso      text PRIMARY KEY CHECK (permiso ~ '^[a-z_]+:[a-z_]+:[a-z_]+$'),  -- recurso:accion:alcance
    descripcion  text NOT NULL
);

CREATE TABLE seguridad.rol_permiso (
    rol_id   smallint NOT NULL REFERENCES seguridad.rol,
    permiso  text NOT NULL REFERENCES seguridad.permiso,
    PRIMARY KEY (rol_id, permiso)
);

CREATE TABLE seguridad.usuario (
    usuario_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    persona_id      bigint NOT NULL UNIQUE REFERENCES padron.persona,   -- siempre persona física
    rol_id          smallint NOT NULL REFERENCES seguridad.rol,
    notaria_id      bigint REFERENCES padron.notaria,                  -- obligatorio si rol = NOT
    correo          citext NOT NULL UNIQUE,
    correo_verificado_en  timestamptz,
    celular         varchar(15) NOT NULL CHECK (celular ~ '^\+52\d{10}$'),
    celular_verificado_en timestamptz,
    password_hash   text NOT NULL,                         -- Argon2id (PHC string)
    totp_secreto_cifrado bytea,                            -- cifrado en la app con clave del KMS
    estado          catalogo.estado_usuario NOT NULL DEFAULT 'pendiente',
    intentos_fallidos smallint NOT NULL DEFAULT 0,
    bloqueado_hasta timestamptz,
    creado_en       timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE seguridad.sesion (
    sesion_id     uuid PRIMARY KEY DEFAULT uuidv7(),
    usuario_id    bigint NOT NULL REFERENCES seguridad.usuario,
    inicio        timestamptz NOT NULL DEFAULT now(),
    ultimo_uso    timestamptz NOT NULL DEFAULT now(),
    expira        timestamptz NOT NULL,
    mfa_en        timestamptz,                             -- elevación por segundo factor
    ip            inet,
    user_agent    text,
    revocada_en   timestamptz
);

CREATE TABLE seguridad.token_un_uso (                    -- verificación de correo, recuperación
    token_hash    bytea PRIMARY KEY,                       -- sha256 del token; el token nunca se guarda
    usuario_id    bigint NOT NULL REFERENCES seguridad.usuario,
    proposito     text NOT NULL CHECK (proposito IN ('verificar_correo', 'recuperar_password')),
    expira        timestamptz NOT NULL,
    usado_en      timestamptz
);

-- ---------------------------------------------------------------------
-- TRÁMITES, DOCUMENTOS Y EMISIONES
-- ---------------------------------------------------------------------
CREATE SEQUENCE tramites.folio_seq;

CREATE TABLE tramites.tramite (
    tramite_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    folio           text NOT NULL UNIQUE
                    DEFAULT 'CAT-' || to_char(now(), 'YYYY') || '-' || lpad(nextval('tramites.folio_seq')::text, 6, '0'),
    tipo            catalogo.tipo_tramite NOT NULL,
    estado          catalogo.estado_tramite NOT NULL DEFAULT 'recibido',
    solicitante_id  bigint NOT NULL REFERENCES seguridad.usuario,   -- quien lo inicia
    titular_id      bigint NOT NULL REFERENCES padron.persona,      -- a nombre de quien
    instrumento_id  bigint REFERENCES padron.instrumento_publico,   -- si lo tramita una notaría
    atendido_por    bigint REFERENCES seguridad.usuario,            -- ventanilla
    autorizado_por  bigint REFERENCES seguridad.usuario,            -- director
    fecha_solicitud timestamptz NOT NULL DEFAULT now(),
    fecha_limite    date NOT NULL,                                  -- 15 días hábiles, calculado en la app
    observaciones   text,
    version         integer NOT NULL DEFAULT 1,                     -- bloqueo optimista
    CONSTRAINT sod_autoriza CHECK (autorizado_por IS NULL OR autorizado_por <> atendido_por),
    CONSTRAINT sod_autoriza_solicitante CHECK (autorizado_por IS NULL OR autorizado_por <> solicitante_id)
);

CREATE TABLE tramites.tramite_predio (                   -- N:M; fusión y subdivisión
    tramite_id  bigint NOT NULL REFERENCES tramites.tramite,
    predio_id   bigint NOT NULL REFERENCES cartografia.predio,
    rol         text NOT NULL DEFAULT 'objeto' CHECK (rol IN ('objeto', 'origen', 'resultado')),
    PRIMARY KEY (tramite_id, predio_id)
);

CREATE TABLE tramites.tramite_evento (                   -- historial de estados (máquina de estados)
    evento_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id    bigint NOT NULL REFERENCES tramites.tramite,
    de_estado     catalogo.estado_tramite,
    a_estado      catalogo.estado_tramite NOT NULL,
    usuario_id    bigint REFERENCES seguridad.usuario,   -- NULL = sistema
    motivo        text,
    creado_en     timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE tramites.acuse_solicitud (
    acuse_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id  bigint NOT NULL UNIQUE REFERENCES tramites.tramite,
    sello       text NOT NULL,                             -- firma HMAC de folio+fecha+documentos
    creado_en   timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE tramites.documento (
    documento_id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id        bigint NOT NULL REFERENCES tramites.tramite,
    tipo_documento_id smallint NOT NULL REFERENCES catalogo.tipo_documento,
    storage_key       text NOT NULL UNIQUE,                -- llave del objeto en Cloudflare R2
    sha256            bytea NOT NULL,
    mime              text NOT NULL CHECK (mime IN ('application/pdf', 'image/jpeg', 'image/png')),
    bytes             integer NOT NULL CHECK (bytes BETWEEN 1 AND 15728640),   -- 15 MB
    datos_capturados  jsonb NOT NULL DEFAULT '{}'::jsonb,  -- lo leído del QR / OCR / captura
    estado            catalogo.estado_documento NOT NULL DEFAULT 'pendiente',
    motivo_rechazo    text,
    revisado_por      bigint REFERENCES seguridad.usuario,
    fecha_vigencia    date,
    subido_en         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT rechazo_con_motivo CHECK (estado <> 'rechazado' OR motivo_rechazo IS NOT NULL),
    CONSTRAINT manual_con_revisor CHECK (estado <> 'aprobado_manual' OR revisado_por IS NOT NULL)
);

CREATE TABLE tramites.validacion_externa (               -- cada llamada a un proveedor sandbox
    validacion_id  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    documento_id   bigint REFERENCES tramites.documento,
    persona_id     bigint REFERENCES padron.persona,
    proveedor      text NOT NULL,                          -- 'renapo_proveedor', 'ine_proveedor', ...
    operacion      text NOT NULL,                          -- 'curp', 'ine_vigencia', 'acta_qr'...
    request_id     text,
    resultado      text NOT NULL CHECK (resultado IN ('coincide', 'no_coincide', 'error', 'timeout')),
    respuesta      jsonb NOT NULL,
    latencia_ms    integer NOT NULL,
    creado_en      timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE tramites.orden_trabajo (
    ot_id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id     bigint NOT NULL REFERENCES tramites.tramite,
    tipo           catalogo.movimiento NOT NULL,
    estado         catalogo.estado_ot NOT NULL DEFAULT 'abierta',
    abierta_por    bigint NOT NULL REFERENCES seguridad.usuario,     -- ventanilla
    editor_id      bigint REFERENCES seguridad.usuario,
    autorizada_por bigint REFERENCES seguridad.usuario,              -- director
    fecha_apertura timestamptz NOT NULL DEFAULT now(),
    fecha_cierre   timestamptz,
    CONSTRAINT sod_editor CHECK (autorizada_por IS NULL OR autorizada_por <> editor_id),
    CONSTRAINT sod_apertura CHECK (autorizada_por IS NULL OR autorizada_por <> abierta_por)
);

ALTER TABLE cartografia.predio_geom_hist
    ADD CONSTRAINT predio_geom_hist_ot_fk FOREIGN KEY (ot_id) REFERENCES tramites.orden_trabajo;
ALTER TABLE padron.propietario_predio
    ADD CONSTRAINT propietario_predio_tramite_fk FOREIGN KEY (tramite_id) REFERENCES tramites.tramite;

CREATE TABLE tramites.ot_predio (
    ot_id      bigint NOT NULL REFERENCES tramites.orden_trabajo,
    predio_id  bigint NOT NULL REFERENCES cartografia.predio,
    geom_borrador geometry(MultiPolygon, 4326) CHECK (geom_borrador IS NULL OR ST_IsValid(geom_borrador)),
    PRIMARY KEY (ot_id, predio_id)
);

CREATE TABLE tramites.ficha_catastral (
    ficha_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    predio_id   bigint NOT NULL REFERENCES cartografia.predio,
    tramite_id  bigint NOT NULL REFERENCES tramites.tramite,
    movimiento  catalogo.movimiento NOT NULL,
    causa       text NOT NULL,
    fecha       timestamptz NOT NULL DEFAULT now()
);

-- Cédula: columnas clave para consultar + snapshot jsonb con TODO el formato DGCV-015,
-- de donde se genera el PDF. Inmutable salvo el campo estado.
CREATE TABLE tramites.cedula_catastral (
    cedula_id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    codigo_verificacion uuid NOT NULL DEFAULT uuidv7() UNIQUE,   -- va en el QR
    folio              text NOT NULL UNIQUE,
    tramite_id         bigint NOT NULL UNIQUE REFERENCES tramites.tramite,
    predio_id          bigint NOT NULL REFERENCES cartografia.predio,
    clave_catastral    char(22) NOT NULL,
    tipo_valor         text NOT NULL CHECK (tipo_valor IN ('catastral', 'provisional')),
    valor_terreno      numeric(14,2) NOT NULL,
    valor_construcciones numeric(14,2) NOT NULL,
    valor_catastral_total numeric(14,2) GENERATED ALWAYS AS (valor_terreno + valor_construcciones) STORED,
    datos_formato      jsonb NOT NULL,                     -- secciones 1-14 del DGCV-015
    pdf_storage_key    text NOT NULL,
    pdf_sha256         bytea NOT NULL,
    firmada_por        bigint NOT NULL REFERENCES seguridad.usuario,
    fecha_emision      timestamptz NOT NULL DEFAULT now(),
    fecha_vencimiento  date NOT NULL,
    version            integer NOT NULL DEFAULT 1,
    sustituye_a        bigint UNIQUE REFERENCES tramites.cedula_catastral,
    estado             catalogo.estado_emitido NOT NULL DEFAULT 'vigente',
    CONSTRAINT vigencia_90 CHECK (fecha_vencimiento = (fecha_emision AT TIME ZONE 'America/Mexico_City')::date + 90)
);

CREATE TABLE tramites.constancia_no_adeudo (
    constancia_id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    codigo_verificacion uuid NOT NULL DEFAULT uuidv7() UNIQUE,
    folio               text NOT NULL UNIQUE,
    tramite_id          bigint NOT NULL UNIQUE REFERENCES tramites.tramite,
    predio_id           bigint NOT NULL REFERENCES cartografia.predio,
    periodos_verificados jsonb NOT NULL,                  -- [{ejercicio, periodo, saldo}]
    pdf_storage_key     text NOT NULL,
    pdf_sha256          bytea NOT NULL,
    fecha_emision       timestamptz NOT NULL DEFAULT now(),
    fecha_vencimiento   date NOT NULL,
    estado              catalogo.estado_emitido NOT NULL DEFAULT 'vigente',
    CONSTRAINT vigencia_60 CHECK (fecha_vencimiento = (fecha_emision AT TIME ZONE 'America/Mexico_City')::date + 60)
);

-- ---------------------------------------------------------------------
-- PAGOS (Openpay)
-- ---------------------------------------------------------------------
CREATE TABLE pagos.orden_pago (
    orden_pago_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tramite_id      bigint NOT NULL REFERENCES tramites.tramite,
    order_id        text NOT NULL UNIQUE,                  -- se manda a Openpay como order_id (idempotencia)
    monto           numeric(12,2) NOT NULL CHECK (monto > 0),
    fecha_limite    timestamptz NOT NULL,
    estado          catalogo.estado_orden_pago NOT NULL DEFAULT 'pendiente',
    creado_en       timestamptz NOT NULL DEFAULT now()
);
-- Una sola orden viva por trámite
CREATE UNIQUE INDEX orden_pago_una_pendiente ON pagos.orden_pago (tramite_id) WHERE estado = 'pendiente';

CREATE TABLE pagos.orden_pago_concepto (
    orden_pago_id  bigint NOT NULL REFERENCES pagos.orden_pago,
    renglon        smallint NOT NULL,
    tarifa_id      bigint NOT NULL REFERENCES catalogo.tarifa,
    descripcion    text NOT NULL,
    monto          numeric(12,2) NOT NULL CHECK (monto >= 0),
    PRIMARY KEY (orden_pago_id, renglon)
);

CREATE TABLE pagos.pago (                                -- un cargo de Openpay
    pago_id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    orden_pago_id     bigint NOT NULL REFERENCES pagos.orden_pago,
    openpay_id        text NOT NULL UNIQUE,                -- transaction id
    metodo            catalogo.metodo_pago NOT NULL,
    estado            catalogo.estado_pago NOT NULL DEFAULT 'in_progress',
    monto             numeric(12,2) NOT NULL CHECK (monto > 0),
    referencia        text,                                -- referencia Paynet o CLABE SPEI
    url_comprobante   text,                                -- barcode_url / PDF de instrucciones
    autorizacion      text,                                -- código de autorización (tarjeta)
    error_code        integer,
    creado_en         timestamptz NOT NULL DEFAULT now(),
    completado_en     timestamptz,
    CONSTRAINT completado_con_fecha CHECK (estado <> 'completed' OR completado_en IS NOT NULL)
);

CREATE TABLE pagos.webhook_evento (                      -- bandeja de entrada idempotente
    webhook_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo           text NOT NULL,                          -- charge.succeeded, charge.failed, ...
    openpay_id     text NOT NULL,                          -- transaction.id del cuerpo
    cuerpo         jsonb NOT NULL,
    recibido_en    timestamptz NOT NULL DEFAULT now(),
    procesado_en   timestamptz,
    error          text,
    UNIQUE (tipo, openpay_id)
);

CREATE SEQUENCE pagos.folio_recibo_seq;

CREATE TABLE pagos.recibo_oficial (
    recibo_id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    codigo_verificacion uuid NOT NULL DEFAULT uuidv7() UNIQUE,
    folio               text NOT NULL UNIQUE
                        DEFAULT 'REC-' || to_char(now(), 'YYYY') || '-' || lpad(nextval('pagos.folio_recibo_seq')::text, 7, '0'),
    pago_id             bigint NOT NULL UNIQUE REFERENCES pagos.pago,
    tipo_recibo         text NOT NULL,
    observaciones       text,
    firma_autoridad     text NOT NULL,
    pdf_storage_key     text NOT NULL,
    emitido_en          timestamptz NOT NULL DEFAULT now(),
    cancelado_en        timestamptz,
    cancelado_por       bigint REFERENCES seguridad.usuario,
    motivo_cancelacion  text,
    CONSTRAINT cancelacion_justificada CHECK (cancelado_en IS NULL OR (cancelado_por IS NOT NULL AND motivo_cancelacion IS NOT NULL))
);

-- ampara: el recibo respalda una cédula o una constancia
ALTER TABLE tramites.cedula_catastral     ADD COLUMN recibo_id bigint UNIQUE REFERENCES pagos.recibo_oficial;
ALTER TABLE tramites.constancia_no_adeudo ADD COLUMN recibo_id bigint UNIQUE REFERENCES pagos.recibo_oficial;

-- ---------------------------------------------------------------------
-- AUDITORÍA Y COLA DE TRABAJOS
-- ---------------------------------------------------------------------
CREATE TABLE auditoria.bitacora (
    bitacora_id    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    usuario_id     bigint,                                 -- sin FK: la bitácora sobrevive a todo
    accion         text NOT NULL,                          -- INSERT / UPDATE / DELETE / evento de dominio
    entidad        text NOT NULL,                          -- esquema.tabla
    entidad_id     text NOT NULL,
    valor_anterior jsonb,
    valor_nuevo    jsonb,
    fecha_hora     timestamptz NOT NULL DEFAULT clock_timestamp(),
    hash_anterior  bytea,
    hash           bytea NOT NULL
);

CREATE TABLE auditoria.cola_trabajo (
    trabajo_id     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    tipo           text NOT NULL,                          -- 'validar_documento', 'vencer_cedulas', ...
    payload        jsonb NOT NULL,
    ejecutar_en    timestamptz NOT NULL DEFAULT now(),
    intentos       smallint NOT NULL DEFAULT 0,
    max_intentos   smallint NOT NULL DEFAULT 5,
    bloqueado_hasta timestamptz,
    terminado_en   timestamptz,
    ultimo_error   text
);

-- =====================================================================
-- ÍNDICES
-- =====================================================================
CREATE INDEX municipio_geom_gix     ON cartografia.municipio  USING gist (geom);
CREATE INDEX region_geom_gix        ON cartografia.region     USING gist (geom);
CREATE INDEX manzana_geom_gix       ON cartografia.manzana    USING gist (geom);
CREATE INDEX colonia_geom_gix       ON cartografia.colonia    USING gist (geom);
CREATE INDEX tramo_geom_gix         ON cartografia.tramo_calle USING gist (geom);
CREATE INDEX predio_geom_gix        ON cartografia.predio     USING gist (geom) WHERE estado <> 'baja';
CREATE INDEX construccion_geom_gix  ON cartografia.construccion USING gist (geom) WHERE vigente;
CREATE INDEX predio_manzana_ix      ON cartografia.predio (manzana_id);
CREATE INDEX predio_estado_ix       ON cartografia.predio (estado);
CREATE INDEX construccion_predio_ix ON cartografia.construccion (predio_id);
CREATE INDEX propietario_persona_ix ON padron.propietario_predio (persona_id) WHERE upper_inf(vigencia);
CREATE INDEX propietario_predio_ix  ON padron.propietario_predio (predio_id)  WHERE upper_inf(vigencia);
CREATE INDEX tramite_titular_ix     ON tramites.tramite (titular_id);
CREATE INDEX tramite_estado_ix      ON tramites.tramite (estado, fecha_limite);
CREATE INDEX documento_tramite_ix   ON tramites.documento (tramite_id);
CREATE INDEX documento_revision_ix  ON tramites.documento (subido_en) WHERE estado = 'en_revision_manual';
CREATE UNIQUE INDEX cedula_una_vigente ON tramites.cedula_catastral (predio_id) WHERE estado = 'vigente';
CREATE INDEX pago_orden_ix          ON pagos.pago (orden_pago_id);
CREATE INDEX webhook_pendiente_ix   ON pagos.webhook_evento (recibido_en) WHERE procesado_en IS NULL;
CREATE INDEX bitacora_entidad_ix    ON auditoria.bitacora (entidad, entidad_id);
CREATE INDEX cola_lista_ix          ON auditoria.cola_trabajo (ejecutar_en) WHERE terminado_en IS NULL;

-- =====================================================================
-- REGLAS EN TRIGGERS
-- =====================================================================

-- 1) Geometría del predio: área en UTM 15N, dentro del municipio y de su manzana,
--    sin traslape con predios vivos (interiores que se cruzan; tocarse en el borde sí se permite).
CREATE FUNCTION cartografia.fn_predio_geom() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_choca bigint;
BEGIN
    IF NEW.geom IS NULL THEN
        RETURN NEW;
    END IF;
    NEW.superficie_calc_m2 := round(ST_Area(ST_Transform(NEW.geom, 32615))::numeric, 2);

    IF NOT EXISTS (SELECT 1 FROM cartografia.municipio m
                   WHERE m.municipio_id = NEW.municipio AND ST_CoveredBy(NEW.geom, m.geom)) THEN
        RAISE EXCEPTION 'El predio queda fuera del límite municipal' USING ERRCODE = 'P0001';
    END IF;

    IF NEW.manzana_id IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM cartografia.manzana z
        WHERE z.manzana_id = NEW.manzana_id AND ST_CoveredBy(NEW.geom, ST_Buffer(z.geom::geography, 0.5)::geometry)) THEN
        RAISE EXCEPTION 'El predio no cae dentro de su manzana' USING ERRCODE = 'P0002';
    END IF;

    SELECT p.predio_id INTO v_choca
    FROM cartografia.predio p
    WHERE p.predio_id <> NEW.predio_id
      AND p.estado <> 'baja'
      AND p.nivel = '00'                       -- los departamentos de condominio comparten suelo
      AND p.geom && NEW.geom
      AND ST_Relate(p.geom, NEW.geom, '2********')
    LIMIT 1;
    IF v_choca IS NOT NULL AND NEW.nivel = '00' THEN
        RAISE EXCEPTION 'Traslape con el predio %', v_choca USING ERRCODE = 'P0003';
    END IF;

    NEW.actualizado_en := now();
    RETURN NEW;
END $$;

CREATE TRIGGER predio_geom_biu
    BEFORE INSERT OR UPDATE OF geom ON cartografia.predio
    FOR EACH ROW EXECUTE FUNCTION cartografia.fn_predio_geom();

-- 2) Al cambiar la geometría, cerrar la versión anterior en el historial
CREATE FUNCTION cartografia.fn_predio_geom_hist() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.geom IS NOT NULL AND OLD.geom IS DISTINCT FROM NEW.geom THEN
        INSERT INTO cartografia.predio_geom_hist (predio_id, geom, vigencia, ot_id)
        VALUES (OLD.predio_id, OLD.geom, tstzrange(OLD.actualizado_en, now()),
                nullif(current_setting('app.ot_id', true), '')::bigint);
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER predio_geom_hist_au
    AFTER UPDATE OF geom ON cartografia.predio
    FOR EACH ROW EXECUTE FUNCTION cartografia.fn_predio_geom_hist();

-- 3) Porcentajes de propiedad vigentes no pasan de 100
CREATE FUNCTION padron.fn_porcentaje() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF (SELECT sum(porcentaje) FROM padron.propietario_predio
        WHERE predio_id = NEW.predio_id AND vigencia && NEW.vigencia) > 100 THEN
        RAISE EXCEPTION 'La suma de porcentajes del predio % excede 100', NEW.predio_id USING ERRCODE = 'P0004';
    END IF;
    RETURN NEW;
END $$;

CREATE CONSTRAINT TRIGGER propietario_porcentaje
    AFTER INSERT OR UPDATE ON padron.propietario_predio
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION padron.fn_porcentaje();

-- 4) Documentos emitidos inmutables: solo cambia estado (vigente -> vencido/sustituido/cancelado)
CREATE FUNCTION tramites.fn_emitido_inmutable() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Los documentos emitidos no se borran' USING ERRCODE = 'P0005';
    END IF;
    -- en BEFORE, las columnas generadas de NEW aún vienen NULL: se excluyen
    IF (to_jsonb(NEW) - 'estado' - 'valor_catastral_total') IS DISTINCT FROM
       (to_jsonb(OLD) - 'estado' - 'valor_catastral_total') THEN
        RAISE EXCEPTION 'Documento emitido inmutable; reexpida en lugar de editar' USING ERRCODE = 'P0005';
    END IF;
    IF OLD.estado <> 'vigente' THEN
        RAISE EXCEPTION 'Estado terminal %', OLD.estado USING ERRCODE = 'P0005';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER cedula_inmutable BEFORE UPDATE OR DELETE ON tramites.cedula_catastral
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_emitido_inmutable();
CREATE TRIGGER constancia_inmutable BEFORE UPDATE OR DELETE ON tramites.constancia_no_adeudo
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_emitido_inmutable();

-- 5) Una cédula nueva sustituye a la anterior vigente del mismo predio
CREATE FUNCTION tramites.fn_cedula_sustituye() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE tramites.cedula_catastral
       SET estado = 'sustituido'
     WHERE predio_id = NEW.predio_id AND estado = 'vigente';
    RETURN NEW;
END $$;

CREATE TRIGGER cedula_sustituye BEFORE INSERT ON tramites.cedula_catastral
    FOR EACH ROW EXECUTE FUNCTION tramites.fn_cedula_sustituye();

-- 6) Bitácora con hash encadenado (sha256 de hash_anterior || fila)
CREATE FUNCTION auditoria.fn_bitacora_hash() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_prev bytea;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('auditoria.bitacora'));   -- serializa la cadena
    SELECT hash INTO v_prev FROM auditoria.bitacora ORDER BY bitacora_id DESC LIMIT 1;
    NEW.hash_anterior := v_prev;
    NEW.hash := digest(coalesce(v_prev, ''::bytea) ||
                       convert_to(concat_ws('|', NEW.usuario_id, NEW.accion, NEW.entidad, NEW.entidad_id,
                                            NEW.valor_anterior::text, NEW.valor_nuevo::text, NEW.fecha_hora::text), 'UTF8'),
                       'sha256');
    RETURN NEW;
END $$;

CREATE TRIGGER bitacora_hash BEFORE INSERT ON auditoria.bitacora
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_bitacora_hash();

CREATE FUNCTION auditoria.fn_bitacora_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'La bitácora es de solo inserción' USING ERRCODE = 'P0006';
END $$;

CREATE TRIGGER bitacora_append_only BEFORE UPDATE OR DELETE ON auditoria.bitacora
    FOR EACH ROW EXECUTE FUNCTION auditoria.fn_bitacora_append_only();

-- 7) Auditoría genérica: se engancha a tablas sensibles
CREATE FUNCTION auditoria.fn_auditar() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS $$
BEGIN
    INSERT INTO auditoria.bitacora (usuario_id, accion, entidad, entidad_id, valor_anterior, valor_nuevo, hash)
    VALUES (nullif(current_setting('app.usuario_id', true), '')::bigint,
            TG_OP, TG_TABLE_SCHEMA || '.' || TG_TABLE_NAME,
            coalesce(to_jsonb(NEW), to_jsonb(OLD)) ->> TG_ARGV[0],
            CASE WHEN TG_OP <> 'INSERT' THEN to_jsonb(OLD) - 'geom' END,
            CASE WHEN TG_OP <> 'DELETE' THEN to_jsonb(NEW) - 'geom' END,
            '\x00'::bytea);
    RETURN coalesce(NEW, OLD);
END $$;

CREATE TRIGGER aud_predio       AFTER INSERT OR UPDATE ON cartografia.predio          FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('predio_id');
CREATE TRIGGER aud_cedula       AFTER INSERT OR UPDATE ON tramites.cedula_catastral   FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('cedula_id');
CREATE TRIGGER aud_pago         AFTER INSERT OR UPDATE ON pagos.pago                  FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('pago_id');
CREATE TRIGGER aud_recibo       AFTER INSERT OR UPDATE ON pagos.recibo_oficial        FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('recibo_id');
CREATE TRIGGER aud_usuario      AFTER INSERT OR UPDATE ON seguridad.usuario           FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('usuario_id');
CREATE TRIGGER aud_rol_permiso  AFTER INSERT OR UPDATE OR DELETE ON seguridad.rol_permiso FOR EACH ROW EXECUTE FUNCTION auditoria.fn_auditar('rol_id');

-- =====================================================================
-- ROW-LEVEL SECURITY (defensa en profundidad; la API también filtra)
-- La API ejecuta como rol 'catastro_app' y por transacción hace:
--   SET LOCAL app.usuario_id = '<id>'; SET LOCAL app.rol = '<CIU|NOT|...>';
-- =====================================================================
CREATE FUNCTION seguridad.rol_actual() RETURNS text LANGUAGE sql STABLE AS
$$ SELECT current_setting('app.rol', true) $$;

CREATE FUNCTION seguridad.persona_actual() RETURNS bigint LANGUAGE sql STABLE AS
$$ SELECT persona_id FROM seguridad.usuario
   WHERE usuario_id = nullif(current_setting('app.usuario_id', true), '')::bigint $$;

ALTER TABLE cartografia.predio ENABLE ROW LEVEL SECURITY;

CREATE POLICY predio_personal ON cartografia.predio FOR SELECT
    USING (seguridad.rol_actual() IN ('VEN', 'EDI', 'DIR', 'ANA'));

CREATE POLICY predio_ciudadano ON cartografia.predio FOR SELECT
    USING (seguridad.rol_actual() = 'CIU' AND EXISTS (
        SELECT 1 FROM padron.propietario_predio pp
        WHERE pp.predio_id = predio.predio_id
          AND pp.persona_id = seguridad.persona_actual()
          AND upper_inf(pp.vigencia)));

CREATE POLICY predio_notaria ON cartografia.predio FOR SELECT
    USING (seguridad.rol_actual() = 'NOT' AND EXISTS (
        SELECT 1 FROM padron.instrumento_predio ip
        JOIN padron.instrumento_publico i USING (instrumento_id)
        JOIN seguridad.usuario u ON u.notaria_id = i.notaria_id
        WHERE ip.predio_id = predio.predio_id
          AND u.usuario_id = nullif(current_setting('app.usuario_id', true), '')::bigint));

CREATE POLICY predio_escritura ON cartografia.predio FOR ALL
    USING (seguridad.rol_actual() IN ('VEN', 'EDI', 'DIR'))
    WITH CHECK (seguridad.rol_actual() IN ('VEN', 'EDI', 'DIR'));

-- Rol de la aplicación: sin DELETE en tablas de negocio
-- (crear el rol en el despliegue: CREATE ROLE catastro_app LOGIN ...)
-- GRANT USAGE ON SCHEMA catalogo, cartografia, padron, tramites, pagos, seguridad, auditoria TO catastro_app;
-- GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA cartografia, padron, tramites, pagos, seguridad TO catastro_app;
-- GRANT SELECT, INSERT ON auditoria.bitacora TO catastro_app;
-- GRANT SELECT ON ALL TABLES IN SCHEMA catalogo TO catastro_app;

-- =====================================================================
-- TESELAS VECTORIALES: función que la API llama con el usuario ya fijado
-- (RLS aplica dentro). Simplifica por zoom para no mandar vértices de más.
-- =====================================================================
CREATE FUNCTION cartografia.mvt_predios(z integer, x integer, y integer)
RETURNS bytea LANGUAGE sql STABLE PARALLEL SAFE AS $$
    WITH limites AS (
        SELECT ST_TileEnvelope(z, x, y) AS env
    ), mvt AS (
        SELECT ST_AsMVTGeom(
                   ST_Transform(CASE WHEN z < 17 THEN ST_SimplifyPreserveTopology(p.geom, 0.000005) ELSE p.geom END, 3857),
                   l.env, 4096, 64, true) AS geom,
               p.uuid_publico::text AS id,
               p.clave_catastral, p.uso::text AS uso, p.estado::text AS estado
        FROM cartografia.predio p, limites l
        WHERE p.estado <> 'baja'
          AND p.geom && ST_Transform(l.env, 4326)
          AND z >= 15
    )
    SELECT ST_AsMVT(mvt, 'predios', 4096, 'geom') FROM mvt;
$$;
