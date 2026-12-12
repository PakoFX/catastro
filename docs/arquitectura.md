# Arquitectura y tecnologías

Catastro Municipal de Coatzacoalcos · versión 0.3.0 · 18 de noviembre de 2026

> PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL
>
> Versión formal en PDF: `docs/especificacion/arquitectura.tex`. Se compila desde `docs/plantillas` con
> `latexmk -lualatex -outdir=../especificacion ../especificacion/arquitectura.tex`.

> **Desde la v0.4.0 el backend es C# (.NET 10), ADR-0005.** Este documento describe la v0.3.0 en Rust.
> La arquitectura no cambió: mismas capas, misma base, mismo contrato. Equivalencias:
>
> | En Rust (v0.3.0) | En C# (v0.4.0) |
> | --- | --- |
> | Axum + Tower, Tokio | ASP.NET Core Minimal APIs (`backend/src/Catastro.Api`) |
> | sqlx con `.sqlx/` offline | Npgsql + Dapper con SQL plano (`Infra/Postgres/`) |
> | `crates/core` (catastro-core) | `backend/src/Catastro.Core` |
> | `crates/datagen` | `backend/src/Catastro.Datagen` (mismos datos con la misma semilla) |
> | utoipa genera `docs/api/openapi.json` | `docs/api/openapi.json` es el contrato; una prueba exige que la API coincida |
> | Typst embebido (typst-as-lib) | CLI de Typst 0.15.0 (`Infra/Pdf.cs`, `Plantillas/`) |
> | ed25519-dalek, rust_decimal | BouncyCastle (Ed25519), `decimal` dentro de `Dinero` |
> | reqwest (Openpay) | `HttpClient` (`Infra/Openpay.cs`) |
> | `cargo test` | xUnit (`backend/tests/`) |

## 1. Resumen ejecutivo

El sistema es un monolito modular en Rust (Axum) con arquitectura hexagonal ligera, una SPA en React y PostgreSQL + PostGIS como núcleo. La base no solo guarda datos: también aplica seguridad (RLS), auditoría (triggers) y la cola de trabajos (outbox). Versión 0.3.0, unas 31 000 líneas de Rust en 3 crates y 29 migraciones.

| Capa | Tecnología | Versión | Dónde vive |
| --- | --- | --- | --- |
| Lenguaje backend | Rust, edición 2024 | workspace 0.3.0 | `Cargo.toml` |
| Framework HTTP | Axum + Tower / tower-http | 0.8 / 0.6 | `crates/api/src/app.rs` |
| Runtime async | Tokio | 1.54 | todo `crates/api` |
| Acceso a BD | sqlx (consultas verificadas en compilación, modo offline con `.sqlx/`) | 0.8 | `crates/api/src/infra/postgres/` |
| Base de datos | PostgreSQL + PostGIS | 17 / 3.5 | `docker-compose.yml`, `db/migrations/` |
| Teselas vectoriales | Martin | 0.18.1 | `infra/martin/config.yaml` |
| OpenAPI | utoipa + utoipa-axum + Swagger UI | 5 / 0.2 / 9 | `app.rs`, `docs/api/openapi.json` |
| PDF | Typst embebido (typst-as-lib) | 0.15 | `crates/api/src/infra/pdf.rs`, `crates/api/plantillas/` |
| Firmas | Ed25519 (ed25519-dalek) + QR en SVG | 2 / 0.14 | `crates/core/src/firmas.rs`, `infra/firma.rs` |
| Contraseñas / 2FA | Argon2 + TOTP (totp-rs), secretos con AES-GCM | 0.5 / 5 / 0.10 | `infra/argon.rs`, `infra/totp.rs` |
| Dinero | rust_decimal (nunca `f64`) | 1.43 | `crates/core/src/valores/dinero.rs` |
| Frontend | React + TypeScript | 19.3 / 7.0 | `apps/web/` |
| Build web | Vite + Bun (gestor y runner de pruebas) | 8.3 / 1.4 | `apps/web/vite.config.ts`, `bun.lock` |
| Ruteo / datos | TanStack Router (por archivos) + TanStack Query | 1.170 / 5.107 | `apps/web/src/routes/` |
| UI | Tailwind 4 + shadcn/ui (Radix) + lucide | 4.3 | `apps/web/src/components/ui/` |
| Formularios | react-hook-form + Zod | 7.92 / 4.6 | `apps/web/src/components/` |
| Cliente API | orval (genera fetch + esquemas Zod desde OpenAPI) | 8.47 | `apps/web/orval.config.ts`, `src/lib/api/` |
| Mapas | MapLibre GL + Terra Draw (edición de polígonos) | 5 / 1.39 | `components/mapa/`, `components/editor/` |
| Pagos | Openpay (solo sandbox) + doble falso | REST vía reqwest | `crates/api/src/infra/openpay.rs` |
| Archivos | Cloudflare R2 (API S3 con rusty-s3) o memoria | 0.11 | `infra/r2.rs`, ADR-0001 |
| Correo | Resend (REST) o doble falso | — | `infra/resend.rs`, ADR-0002 |
| Proxy / TLS | Caddy con Let's Encrypt | 2.10 | `infra/caddy/Caddyfile` |
| Contenedores | Docker Compose, imágenes en GHCR | — | `docker-compose.yml`, ADR-0004 |
| CI/CD | GitHub Actions | — | `.github/workflows/ci.yml`, `desplegar.yml` |
| Pruebas | cargo test, bun test, Playwright, k6 | Playwright 1.65 | `crates/api/tests/`, `apps/web/e2e/`, `tests/k6/` |
| Orquestación local | Makefile | — | `Makefile` |

## 2. Arquitectura general

Es un monorepo con un solo backend (monolito modular), una SPA y una base PostgreSQL que concentra seguridad y auditoría. Caddy publica todo bajo un mismo dominio, así la cookie `SameSite=Strict` viaja sin CORS.

![Arquitectura de despliegue](diagramas/arquitectura.svg)

Las capas públicas del mapa salen directo de la base por Martin; todo lo que toca personas (predios, trámites, pagos) pasa por la API, que abre una transacción con usuario y rol para que RLS filtre. Lo externo nunca se llama con la transacción abierta: se encola y el worker lo ejecuta después del commit.

**Flujo de un trámite que cobra** (por ejemplo, pagar una cédula):

1. La web llama `POST /api/v1/...` con `Idempotency-Key`; el extractor `Sesion` valida la cookie y carga permisos.
2. El servicio abre `Almacen::iniciar` (BEGIN + `set_config`), valida reglas de `catastro-core`, escribe y encola `consultar_cargo` o `emitir_recibo` en `auditoria.cola_trabajo`; COMMIT.
3. Los triggers escriben en `auditoria.bitacora`; el middleware `auditar` registra la solicitud en `auditoria.registro_solicitud`.
4. El worker toma el trabajo, habla con Openpay, genera el PDF con Typst, lo firma con Ed25519, lo sube a R2 y encola el correo para Resend.
5. Llega el webhook de Openpay, se re-consulta el cargo y se concilia; el QR del recibo apunta al verificador público.

**Estructura del monorepo**: `crates/` (core, api, datagen), `apps/web/`, `db/` (migraciones, GeoJSON, INEGI, QGIS), `infra/` (Caddy, Martin, Postgres, Dockerfile web), `tests/` (k6, fixtures), `docs/`, `.agents/skills/`, `Makefile`, `PLAN.md`.

## 3. Backend: Rust + Axum

El backend sigue puertos y adaptadores (hexagonal): `catastro-core` define reglas y *traits*, `catastro-api` los implementa con Postgres, Openpay, R2 y Resend. Un solo binario sirve HTTP, corre el worker y aplica migraciones.

### Crates

| Crate | Rol | IO | Archivos clave |
| --- | --- | --- | --- |
| `catastro-core` | Dominio puro: value objects (`Dinero`, `Curp`, `Rfc`, `ClaveCatastral`), máquinas de estado de trámites, órdenes y pagos, valuación, firmas Ed25519, *traits* de repositorios y puertos | No (sin sqlx, sin tokio) | `src/puertos.rs`, `src/valores/`, `src/tramites.rs`, `src/ordenes.rs` |
| `catastro-api` | HTTP, adaptadores, worker, OpenAPI, PDF | Sí | `src/main.rs`, `src/app.rs`, `src/dominio/`, `src/infra/` |
| `catastro-datagen` | Genera datos sintéticos y carga cartografía de INEGI | Sí (sqlx) | `src/plan.rs`, `src/reales.rs`, `src/personas.rs` |

### Capas dentro de `catastro-api`

Por módulo de dominio (`administracion`, `cuentas`, `estadisticas`, `ordenes`, `pagos`, `predios`, `recibos`, `trabajos`, `tramites`, `verificador`, `salud`):

1. `dominio/<m>/mod.rs`: *handlers* Axum anotados con `#[utoipa::path]`, registrados con `routes!()` en un `OpenApiRouter`. Aquí se valida el permiso con `Sesion::exigir("recurso:accion:alcance")`.
2. `dominio/<m>/modelo.rs`: DTOs de entrada y salida (`ToSchema`) y su traducción a tipos de core.
3. `dominio/<m>/servicio.rs`: casos de uso genéricos sobre `A: Almacen` donde `A::Tx: RepoX + RepoY + ColaTrabajo`. Abren la transacción, ejecutan todo y confirman.
4. `infra/postgres/<m>.rs`: implementación de los `Repo…` sobre `PgTx` con `sqlx::query!` (SQL a mano, verificado en compilación).

### Patrones que sostienen todo

- **Unidad de trabajo + RLS.** `Almacen::iniciar` hace `BEGIN` y `set_config('app.usuario_id' | 'app.rol' | 'app.request_id' | 'app.sistema', …, true)` (`infra/postgres/mod.rs`). Soltar la transacción sin `confirmar` es ROLLBACK.
- **Outbox.** Lo externo se encola en `auditoria.cola_trabajo` dentro de la transacción (`ColaTrabajo::encolar`). El `Worker` (`src/trabajos.rs`) toma trabajos con `FOR UPDATE SKIP LOCKED`, candado de 5 minutos, reintentos con *backoff* y estado `fallido`. Tipos: `enviar_correo`, `consultar_cargo`, `conciliar`, `avisar_tramite`, `emitir_recibo`, `emitir_documento`. Corre en el mismo proceso que la API (`tokio::spawn` en `main.rs`).
- **Observer de auditoría.** El middleware `auditar` arma un `EventoSolicitud` por request; `Auditor` lo reparte a `ObservadorTracing` y `ObservadorBd` (escritor asíncrono por canal hacia `auditoria.registro_solicitud`).
- **Dobles de prueba como adaptadores.** `PasarelaFalsa`, `CorreoFalso` y almacenamiento en memoria se eligen en `main.rs` si faltan llaves en el `.env`.
- **Idempotencia.** `Idempotency-Key` obligatorio en lo que cobra o emite (`src/idempotencia.rs`, tabla `seguridad.idempotencia`).

### Autenticación y autorización

Sesión por cookie opaca `catastro_sesion` (UUID, `HttpOnly; Secure; SameSite=Strict`), no JWT. Cada request privado abre una transacción corta para validar la sesión y cargar permisos (`src/sesion.rs`). Contraseñas con Argon2; el personal necesita TOTP confirmado en la sesión; algunas acciones del ciudadano piden sesión "elevada". Los permisos tienen la forma `recurso:accion:alcance` y son editables por rol (migraciones 0012 y 0027). La base repite la autorización con RLS.

### Errores, capas HTTP y subcomandos

- **Errores.** `AppError` (`src/error.rs`) responde `application/problem+json` con `type` estable (`validacion-fallida`, `no-encontrado`, `conflicto-estado`…) y `campos` por campo. `ErrorDominio` de core se traduce ahí. El extractor `Consulta<T>` sustituye a `Query` para que también los parámetros mal formados salgan en problem+json.
- **Capas HTTP** (`app.rs`): request-id UUIDv7, `TraceLayer`, timeout de 30 s, límite de cuerpo de 16 MiB, CORS con credenciales, Swagger en `/api/v1/docs`.
- **Subcomandos del binario:** `catastro-api` (servidor + worker), `openapi` (imprime la especificación), `migrar` (aplica `db/migrations` embebidas con el usuario dueño), `demo` (usuarios de prueba), `llave` (genera la llave Ed25519 de desarrollo).
- **Documentos y PDF.** Typst embebido genera recibos, cédulas y reportes desde `crates/api/plantillas/`; se firman con Ed25519 y llevan un QR hacia el verificador público (`dominio/verificador.rs`, que usa un pool aparte con el rol `catastro_publico`).

## 4. Base de datos: PostgreSQL 17 + PostGIS 3.5

La base es la pieza con más lógica del proyecto: 29 migraciones (`db/migrations/0001` a `0029`), 7 esquemas, unas 60 tablas, unas 30 funciones, triggers de auditoría e inmutabilidad, y políticas RLS. Cambiar de motor equivale a reescribir buena parte del sistema.

| Esquema | Qué guarda | Tablas representativas |
| --- | --- | --- |
| `catalogo` | Tarifas, valores de suelo y construcción, días inhábiles, requisitos | `tarifa`, `valor_construccion`, `dia_inhabil`, `requisito_tramite` |
| `cartografia` | Geometrías (SRID 4326, áreas en 32615) | `predio`, `manzana`, `colonia`, `region`, `calle`, `tramo_calle`, `construccion`, `predio_geom_hist` |
| `padron` | Personas, propietarios, instrumentos notariales, contratos y recibos de servicio | `persona`, `propietario_predio`, `instrumento_publico`, `recibo_servicio` |
| `tramites` | Trámites, documentos, órdenes de trabajo, emisiones | `tramite`, `tramite_evento`, `documento`, `orden_trabajo`, `documento_emitido`, `oposicion` |
| `pagos` | Órdenes de pago, pagos, recibos oficiales, webhooks | `orden_pago`, `pago`, `recibo_oficial`, `webhook_evento` |
| `seguridad` | Usuarios, roles, permisos, sesiones, llaves de firma, idempotencia | `usuario`, `rol_permiso`, `sesion`, `llave_firma`, `idempotencia` |
| `auditoria` | Bitácora encadenada por hash, registro de solicitudes, cola de trabajos | `bitacora`, `registro_solicitud`, `cola_trabajo`, `verificacion_qr` |

**Convenciones** (cabecera de `0001_schema.sql`): PK `bigint GENERATED ALWAYS AS IDENTITY`; lo que sale al público (QR, enlaces, sesiones) usa `uuid` v7 con la función propia `public.uuidv7()`, que sobra al subir a PostgreSQL 18. Nada se borra: estados y vigencias, con `DELETE` revocado en tablas de negocio. `timestamptz` para instantes, `date` para fechas legales.

**Roles de conexión** (`infra/postgres/00_roles.sh`): dueño (migraciones), `catastro_app` (la API, sujeta a RLS), `catastro_publico` (solo el verificador del QR) y `catastro_martin` (solo capas públicas de teselas).

**Lógica dentro de la base**

- **RLS**: políticas en 0001, 0009, 0010, 0014, 0015, 0016, 0018 y 0020; leen `seguridad.usuario_actual()` y `seguridad.rol_actual()`, que a su vez leen el `set_config` que pone la API.
- **Bitácora**: trigger genérico `auditoria.fn_auditar` en las tablas de negocio; cadena de hashes (`fn_bitacora_hash`, solo inserción) y verificación con `auditoria.verificar_bitacora()` (0013, 0032).
- **Inmutabilidad**: triggers `fn_documento_inmutable`, `fn_emitido_inmutable`, `fn_validar_firma`.
- **Geometría**: `cartografia.mvt_predios(z, x, y)` arma teselas vectoriales de predios con RLS (las sirve la API, no Martin); `validar_trazo` y `motivo_no_movimiento` validan el editor; `predio_geom_hist` guarda versiones.
- **Vistas materializadas** de cobertura de servicios y adeudos (`mv_servicios_*`, `padron.mv_adeudo_predio`), refrescadas con `auditoria.refrescar_vistas()`.
- **Conciliación de pagos**: `pagos.conciliacion_diaria()` y `pagos.v_discrepancia`.

**Migraciones**: `sqlx migrate`, embebidas en el binario (`sqlx::migrate!`). Una migración aplicada no se edita; cada cambio va en la siguiente. Las consultas de Rust están verificadas contra el esquema en compilación; `.sqlx/` guarda esa verificación para compilar sin base (CI y Docker).

## 5. Frontend: React + TypeScript + Vite

La web es una SPA sin servidor propio: Vite la compila, Caddy la sirve como archivos estáticos y todo dato viene de la API por un cliente generado. El contrato con el backend es `docs/api/openapi.json`; si cambia la API, se regenera el cliente y TypeScript marca lo que se rompió.

| Pieza | Elección | Cómo se usa |
| --- | --- | --- |
| Gestor de paquetes y pruebas | Bun 1.4 (`bun.lock`, `bun test`) | El Makefile y el Dockerfile llaman a Bun; no hay npm ni pnpm |
| Build | Vite 8 + `@vitejs/plugin-react`, alias `@` → `src` | Proxy de `/api` → :8080 y `/martin` → :3001 en desarrollo (`vite.config.ts`) |
| Ruteo | TanStack Router basado en archivos, `autoCodeSplitting` | `src/routes/`, árbol generado en `src/routeTree.gen.ts`. Dos zonas: `_publico/` (ciudadano) y `personal/` (back office) |
| Datos del servidor | TanStack Query (hooks generados) | No hay Redux ni Zustand; el estado del servidor vive en la caché de Query. Context solo en `components/ui/form.tsx` (de shadcn) |
| Cliente HTTP | orval → `fetch` + hooks React Query + 178 esquemas Zod | `orval.config.ts` con `runtimeValidation: true`: toda respuesta se valida con Zod. `src/lib/api/{endpoints,modelos}` no se edita a mano |
| Errores | `src/lib/api/cliente.ts` | `interpretarError` convierte problem+json en `ErrorApi` con `campos` que alimentan `setError` de react-hook-form |
| Formularios | react-hook-form + `@hookform/resolvers` + Zod | Esquemas propios en `src/lib/esquemas/` y generados |
| Estilos | Tailwind 4 (plugin de Vite, sin `tailwind.config`) + tokens en `src/styles/theme.css` | Regla del repo: sin clases CSS propias |
| Componentes | shadcn/ui estilo new-york sobre `radix-ui`, `cva`, `tailwind-merge`, iconos lucide, avisos `sonner` | Copiados en `src/components/ui/` (código propio, no dependencia) |
| Mapas | MapLibre GL 5 | `components/mapa/estilo.ts`: capas vectoriales de Martin, teselas de predios de la API (`/api/v1/tiles/predios/{z}/{x}/{y}.mvt`), satélite de Esri y glifos de `demotiles.maplibre.org` |
| Edición geométrica | Terra Draw + adaptador MapLibre | `components/editor/MapaEditor.tsx` (trazo de predios, vértices) |
| Pagos con tarjeta | Openpay.js cargado en tiempo de ejecución | `src/lib/openpay.ts`; solo llaves públicas `VITE_OPENPAY_*`; tokeniza en el navegador |
| Pruebas | `bun test` (unitarias en `src/lib`), Playwright (`e2e/`) | `playwright.config.ts` |

**Rutas.** `_publico/`: inicio, ingreso, registro, segundo factor, recuperar y restablecer, mis predios, mis trámites (con pago), recibos, verificar y `v.$uuid` (verificador del QR), páginas legales. `personal/`: bandeja, órdenes, catálogos, tarifas, roles, usuarios, bitácora, conciliación, trabajos, webhooks, estadísticas y visor catastral.

**Organización**: `components/` por dominio (`tramites`, `pagos`, `predios`, `editor`, `mapa`, `catalogos`, `usuarios`…) más `ui/` (shadcn) y `datos/` (tablas, filtros, paginación). `lib/` tiene utilidades de dominio (`tramites.ts`, `ordenes.ts`, `sesion.ts`, `tema.ts`). La cookie viaja sola porque la web, la API y las teselas comparten origen.

## 6. Cartografía y GIS

La cartografía se sirve por dos caminos separados a propósito: lo público (municipio, regiones, colonias, manzanas, calles, etiquetas) por Martin directo desde la base; los predios, que tocan datos de personas, solo por la API con RLS.

| Fuente | Quién la sirve | Control de acceso | Archivo |
| --- | --- | --- | --- |
| Capas públicas vectoriales | Martin 0.18.1 con `auto_publish: false` y lista explícita de tablas y vistas | Rol `catastro_martin`, sin RLS de usuario | `infra/martin/config.yaml` |
| Teselas de predios (MVT) | API: `GET /api/v1/tiles/predios/{z}/{x}/{y}.mvt` → `cartografia.mvt_predios()` | Sesión + RLS; vacías debajo de z15; ETag con SHA-256 | `dominio/predios/mod.rs`, `0001_schema.sql` |
| Predios propios | API como GeoJSON (pocos) | Sesión + RLS | `components/mapa/MapaPredios.tsx` |
| Satélite | Esri World Imagery (raster externo) | Público | `components/mapa/estilo.ts` |
| Glifos de texto | `demotiles.maplibre.org` (externo) | Público | `estilo.ts` |

**Datos de origen** (`db/`): `predios_coatza_poligonos.geojson` (levantamiento CAD), `db/inegi/*.geojson` (Marco Geoestadístico 2025: `make inegi` deja el original en `db/inegi/crudo/` y `make ajustar` lo ajusta a las calles de OpenStreetMap de `db/osm/`, de `make osm`, para que cuadre con el satelital; ver `db/inegi/ajustar.sql`) y `MapQGIS.qgz` (proyecto QGIS de trabajo). `catastro-datagen` los incrusta con `include_str!`, recorta traslapes, asigna cada predio a su manzana y numera regiones y manzanas en orden catastral (`crates/datagen/src/reales.rs`). Las colonias son ficticias (k-means de manzanas).

**Proyecciones**: geometrías en SRID 4326; áreas en 32615 (UTM 15N). El editor valida trazos en la base (`validar_trazo`) y guarda el historial de geometría.

**Zoom por niveles** (`ZOOM` en `estilo.ts`): municipio hasta 12.5, regiones hasta 14, colonias hasta 15.5, manzanas y lotes desde 16.5, número de lote desde 18.

## 7. Integraciones externas

Cada servicio externo entra por un *trait* de `catastro-core::puertos` y tiene un doble falso; sin llaves en el `.env`, la API arranca igual y usa el doble. Ninguna llamada externa ocurre con una transacción abierta: van por la cola.

| Servicio | Para qué | Puerto (trait) | Adaptador real | Doble | Referencia |
| --- | --- | --- | --- | --- | --- |
| Openpay (sandbox) | Cargos con tarjeta (token de Openpay.js), SPEI y tienda; webhook con Basic Auth y re-consulta del cargo; conciliación diaria | `PasarelaPago` | `infra/openpay.rs` (reqwest; rechaza el host de producción) | `PasarelaFalsa` | Solo sandbox; nunca datos de tarjeta |
| Cloudflare R2 | Documentos subidos y PDF emitidos | `Almacenamiento` | `infra/r2.rs` (API S3 firmada con rusty-s3) | `Archivos::Memoria` | ADR-0001 |
| Resend | Correos de verificación, recuperación y avisos de trámite | `Correos` | `infra/resend.rs` | `CorreoFalso` (solo registra el asunto) | ADR-0002 |
| Firma Ed25519 | Firmar recibos y documentos emitidos | `Firmador` | `infra/firma.rs`, llave en `secrets/` | Sin llave, la emisión espera en la cola | Clave pública en `seguridad.llave_firma` |
| Esri / demotiles | Satélite y glifos del mapa | — (frontend) | URLs en `estilo.ts` | — | Dependencia de red no controlada |

Las respuestas grabadas de Openpay para pruebas están en `tests/fixtures/openpay/`.

## 8. Infraestructura, CI/CD y despliegue

Todo corre en una sola VPS con Docker Compose detrás de Caddy; GitHub Actions compila las imágenes y un runner self-hosted en la VPS las levanta (ADR-0004). El `Makefile` es la única interfaz: local, test, staging y producción son el mismo compose con distinto `.env`.

| Ambiente | Cómo corre | Base | Datos |
| --- | --- | --- | --- |
| `local` | PostGIS (y Martin con el perfil `mapa`) en Docker; API con `cargo run`; web con `bun dev` | :5432 | Sintéticos (`make datos`) |
| `test` | PostGIS desechable en :5433, se borra al final (`make test`) | :5433 | Los crea cada prueba |
| `staging` / `produccion` | Todo en contenedores: `postgis`, `martin`, `migraciones` (una sola vez), `api`, `web` (Caddy + SPA) | Solo red de Docker | Producción sin padrón sintético; `make sembrar` crea usuarios demo y la llave |

**Archivos de infraestructura**

- `docker-compose.yml`: servicios comunes (PostGIS 17-3.5, Martin 0.18.1). `infra/docker-compose.despliegue.yml` se suma en staging y producción y quita los puertos públicos.
- `crates/api/Dockerfile`: `rust:1-slim-trixie` + cargo-chef (caché de dependencias), `SQLX_OFFLINE=true`, imagen final `debian:trixie-slim` con usuario sin privilegios y healthcheck a `/api/v1/salud/lista`. Incluye `catastro-datagen`.
- `infra/web/Dockerfile`: `oven/bun:1.4` compila; `caddy:2.10-alpine` sirve. Las llaves públicas de Openpay entran como `ARG` en la compilación.
- `infra/caddy/Caddyfile`: un solo origen (`/api/*` → api, `/martin/*` → martin, el resto → SPA con `try_files`), HTTPS automático, HSTS, `X-Frame-Options DENY`, caché inmutable en `/assets`.
- `infra/postgres/00_roles.sh`: crea los roles `catastro_app`, `catastro_publico` y `catastro_martin` al iniciar el contenedor por primera vez.
- Secretos: `.env.<ambiente>` y `secrets/firma.key` fuera de git; en producción viven en `~/catastro` de la VPS.

**Pipelines**

1. `ci.yml` (PR a `develop` o `main`, push a `develop`): trabajo **API** = `cargo fmt --check`, `clippy -D warnings`, `make test` (incluye que `openapi.json` esté al día). Trabajo **Web** = cliente orval al día (`git diff --exit-code`), `tsc`, `bun test`, Playwright (API simulada con `page.route`), `vite build`.
2. `desplegar.yml` (push a `main` o manual con un SHA): construye `ghcr.io/<repo>-api` y `-web` etiquetadas con el SHA, y el runner de la VPS corre `make desplegar AMBIENTE=produccion`. Revertir = volver a correrlo con un SHA viejo (las migraciones no se revierten).

Dominio de producción: pakofx.online; se despliega con cada push a `main`.

## 9. Pruebas y calidad

Hay unas 170 pruebas en Rust más pruebas unitarias y e2e en la web; las de integración de la API corren contra un PostGIS real, así que RLS, triggers y migraciones quedan probados de verdad.

| Nivel | Herramienta | Dónde | Qué cubre |
| --- | --- | --- | --- |
| Unitarias de dominio | `cargo test` | `crates/core/src/**` (módulos `#[cfg(test)]`) | Value objects, transiciones de estado, cálculos |
| Integración API | `cargo test` + PostGIS en :5433 | `crates/api/tests/` (27 archivos; helpers en `tests/comun/mod.rs`) | Handlers HTTP completos, RLS, worker, idempotencia |
| Contrato | Prueba que compara `openapi.json`; CI de web que regenera orval | `make check`, `ci.yml` | API y cliente no se desincronizan |
| Unitarias web | `bun test` | `src/lib/*.test.ts` | Formato, utilidades, cliente |
| E2E web | Playwright (Chromium) con API simulada | `apps/web/e2e/*.spec.ts` | Pago, editor, emisión, movimiento, recibos, verificador |
| Carga | k6: `humo`, `carga` (200 VU, 30 min), `estres`, `pico` (1000 VU), `resistencia` (4 h) | `tests/k6/catastro.js`, `make estres` | Umbrales de la ERS §10.2 |
| Estático | rustfmt, clippy (`unwrap_used` y `expect_used` en warn, `unsafe_code` prohibido), `tsc` | `clippy.toml`, `rustfmt.toml`, `Cargo.toml` | Estilo y errores comunes |

Todavía no hay pruebas de accesibilidad automatizadas (pendiente en `PLAN.md`).

## 10. Proceso y documentación

El proyecto se gobierna por documentos que mandan sobre el código: la ERS es la fuente de verdad, `PLAN.md` define el orden por fases y los ADR registran las decisiones de infraestructura.

- **Requerimientos**: `docs/requerimientos/ERS.md` (identificadores como `RF-TRA-01` o `RF-PAG-05`, citados en el código y en los tags de OpenAPI).
- **Plan**: `PLAN.md` con fases 0 a 10; 63 casillas hechas y 8 abiertas.
- **ADR** (`docs/adr/`): 0001 archivos en Cloudflare R2, 0002 correo con Resend, 0003 Git Flow, 0004 despliegue en VPS con GHCR.
- **API**: `docs/api/openapi.json` generado por `make openapi`; Swagger en `/api/v1/docs`.
- **Documentos formales**: LaTeX con la plantilla institucional (`docs/plantillas/`), identidad gráfica en `docs/identidad/`, prototipo visual en `docs/prototipo/`, notas de versión en `docs/versiones/`.
- **Git Flow** (ADR-0003): `feature/*` y `bugfix/*` desde `develop` con «Rebase and merge»; `release/X.Y.Z` y `hotfix/X.Y.Z` a `main` con merge commit y etiqueta, y back-merge a `develop`. Conventional Commits en español.
- **Skills para agentes de IA** (`.agents/skills/`, enlazadas como `.claude/skills` y `.agent`): `catastro-flujo`, `catastro-backend`, `catastro-frontend`, `catastro-docs`. `AGENTS.md` es la instrucción base; `CLAUDE.md` la importa y `GEMINI.md` es un enlace.
- **Marcador de deuda**: los comentarios `ponytail:` (43 en el código) señalan simplificaciones conscientes y cómo crecerlas.

## 11. Guía de cambios: qué se rompe si cambias cada pieza

Lo fácil de cambiar son los adaptadores externos (Openpay, R2, Resend, mapas base), porque ya están detrás de un *trait* con doble falso. Lo caro es todo lo que toca PostgreSQL, porque la seguridad, la auditoría y la cola viven dentro de la base.

| Si quieres cambiar… | Por ejemplo a… | Qué tocas | Costo | Lo que debes saber |
| --- | --- | --- | --- | --- |
| Pasarela de pago (Openpay) | Stripe, Mercado Pago, Conekta | Nuevo adaptador de `PasarelaPago` en `crates/api/src/infra/`; webhook en `dominio/pagos/mod.rs`; `src/lib/openpay.ts` y `components/pagos/FormularioTarjeta.tsx`; fixtures; `VITE_OPENPAY_*` en el Dockerfile web y en CI | Medio | El dominio (`core/pagos.rs`, órdenes, conciliación) no cambia. Revisa los estados de cargo, el modelo de webhook (Openpay no firma; por eso se re-consulta) y la conciliación diaria, que asume la API de listado de Openpay. La regla de solo sandbox está en AGENTS.md y en la ERS |
| Almacenamiento (R2) | S3, MinIO, disco local | `infra/r2.rs` y el enum de `infra/archivos.rs` | Bajo | rusty-s3 habla S3 genérico: S3 o MinIO casi solo cambian variables. Actualiza ADR-0001 |
| Correo (Resend) | SMTP, SES, Brevo | Nuevo adaptador de `Correos`; plantillas en `src/correos.rs` | Bajo | Los correos ya salen por la cola; nada más cambia. Actualiza ADR-0002 |
| Generador de PDF (Typst) | wkhtmltopdf, Chromium, LaTeX | `infra/pdf.rs`, `crates/api/plantillas/`, fuentes en `assets/` | Medio | Typst va embebido en el binario (sin dependencias de sistema); un motor externo complica el Dockerfile. Las firmas son sobre el contenido, no sobre el PDF |
| Framework HTTP (Axum) | Actix, Rocket, Poem | Todos los `dominio/*/mod.rs`, extractores (`sesion.rs`, `consulta.rs`, `idempotencia.rs`), `app.rs`, `auditoria/`, pruebas de integración | Alto | Los servicios y `catastro-core` sobreviven. utoipa-axum y tower-http están atados a Axum; perderías el router que genera OpenAPI solo |
| Lenguaje del backend (Rust) | Node/Nest, Go, Python/FastAPI, .NET | Reescritura de `crates/` (unas 31 000 líneas) | Muy alto | Se conservan migraciones, RLS, triggers, OpenAPI (como contrato) y toda la web. Habría que replicar la transacción por request con `set_config`, el outbox, la idempotencia y el observer |
| Acceso a datos (sqlx) | Diesel, SeaORM, otro ORM | `infra/postgres/*.rs` (unas 4 000 líneas), `.sqlx/`, `make openapi` | Alto | sqlx verifica el SQL contra el esquema en compilación; un ORM pierde eso y suele pelear con PostGIS, vistas y funciones SQL |
| Base de datos | MySQL, SQL Server, MongoDB | Las 29 migraciones, RLS, triggers, funciones, vistas materializadas, PostGIS, `mvt_predios`, Martin | Muy alto | No recomendable: RLS, bitácora encadenada, teselas MVT y la cola con `SKIP LOCKED` dependen de PostgreSQL. Subir a PostgreSQL 18 sí es barato (y permite borrar la `uuidv7()` propia) |
| Servidor de teselas (Martin) | pg_tileserv, GeoServer, PMTiles | `infra/martin/config.yaml`, servicio en compose, ruta `/martin` en Caddy y Vite, `martin()` en `estilo.ts` | Bajo-medio | Los predios no pasan por Martin (van por la API con RLS); solo cambian las capas públicas. Nunca publiques `cartografia.predio` sin RLS |
| Librería de mapas (MapLibre) | Leaflet, OpenLayers, Mapbox | `components/mapa/*`, `components/editor/*`, `components/estadisticas/MapaCobertura.tsx`, Terra Draw | Medio-alto | Leaflet no maneja bien teselas vectoriales; OpenLayers sí. Terra Draw tiene adaptadores para varias. Mapbox exige token y licencia |
| Framework web (React) | Vue, Svelte, Angular | Todo `apps/web/src` | Muy alto | Se reutilizan el contrato OpenAPI, Zod y Tailwind; orval genera clientes para Vue, Svelte y Angular. shadcn tiene versiones para Vue y Svelte |
| Ruteo / datos (TanStack) | React Router, SWR, Redux | `src/routes/`, `routeTree.gen.ts`, `orval.config.ts` (`client`) | Medio | Los hooks los genera orval; cambiar `client` en `orval.config.ts` regenera todo, pero cambia cada componente que usa `useQuery` |
| UI (Tailwind + shadcn) | MUI, Chakra, Bootstrap | `components/ui/`, todas las clases en JSX, `styles/theme.css` | Alto | Regla del repo: sin CSS propio, solo Tailwind; cambiarla es una decisión de política, no solo técnica. Los tokens de color también alimentan el mapa (`colorDeToken`) |
| Gestor JS (Bun) | npm, pnpm, Node | `bun.lock`, scripts, `infra/web/Dockerfile`, `ci.yml`, Makefile; pruebas `bun test` | Bajo-medio | Habría que migrar `bun test` a Vitest; lo demás es intercambiable |
| Autenticación | JWT, OAuth/Keycloak, Clerk | `sesion.rs`, `dominio/cuentas/`, `seguridad.sesion`, RLS (`usuario_actual()`), web (`lib/sesion.ts`) | Alto | La cookie opaca permite revocar sesiones y sostiene el `SameSite=Strict` de un solo origen. Con JWT tendrías que seguir poniendo `set_config` por request para RLS |
| Despliegue (VPS + Compose) | Kubernetes, Fly.io, Render, Railway | `infra/`, `desplegar.yml`, Makefile, ADR-0004 | Medio | El worker vive dentro de la API: con varias réplicas funciona (usa `SKIP LOCKED`), pero el observer de auditoría y la validación de sesión asumen poco tráfico. PostGIS necesita volumen persistente o un servicio administrado con PostGIS |
| Separar el worker | Contenedor propio | `main.rs` (ya marcado con `ponytail`), compose | Bajo | El código ya está aislado en `trabajos.rs`; basta un subcomando nuevo y un servicio en compose |

**Reglas que cualquier cambio debe respetar** (AGENTS.md): API bajo `/api/v1` con problem+json; transacción por request con `set_config`; OpenAPI y cliente generados (nada a mano); UUID v7 en lo público; Zod en toda frontera web; nada externo con la transacción abierta; `Dinero` y nunca `f64`; las migraciones aplicadas no se editan.

**Lista mínima para cualquier cambio**

1. Si cambia un endpoint: `make openapi` y `bun run api:generar` en `apps/web`; CI falla si no.
2. Si cambia el esquema: nueva migración `0030_*.sql`, nunca editar una vieja; luego `make openapi` para refrescar `.sqlx/`.
3. Si agregas un servicio externo: *trait* en `core/puertos.rs`, adaptador en `api/infra/`, doble falso, trabajo en la cola y ADR nuevo.
4. Si cambias infraestructura: revisa el `Makefile`, ambos compose, el Caddyfile, los Dockerfile, los dos workflows y `docs/despliegue.md`.
5. Actualiza la ERS, `PLAN.md` y la skill correspondiente en `.agents/skills/` si cambia una regla.

## 12. Riesgos, deuda técnica y observaciones

El riesgo operativo mayor es que no hay respaldos automáticos de una base que vive en una sola VPS. En el código, la deuda está bien señalada con `ponytail:` y casi toda es de escala, no de diseño.

| Hallazgo | Dónde | Impacto | Sugerencia |
| --- | --- | --- | --- |
| Sin respaldos automáticos de la base | `docs/despliegue.md` (Pendiente) | Alto: la VPS es punto único de falla | `pg_dump` diario a R2 desde un cron o un contenedor |
| La IP del registro de solicitudes es la del socket; detrás de Caddy siempre será la de Caddy | `crates/api/src/auditoria/mod.rs:96` | Medio: la auditoría en producción no identifica al cliente | Leer `X-Forwarded-For` solo si viene del proxy de confianza |
| El canal del observer de BD es acotado y descarta eventos si la base se atora | `auditoria/observadores.rs:33` | Medio: huecos en `registro_solicitud` bajo carga | Medirlo con k6 antes de decidir |
| Dos registros simultáneos con la misma CURP dan 500 en vez de 409 | `dominio/cuentas/servicio.rs:45` | Bajo | Traducir la violación de `UNIQUE` a `Conflicto` |
| Un código TOTP se puede reutilizar dentro de su ventana de 30 s | `dominio/cuentas/servicio.rs:327` | Bajo-medio (seguridad) | Guardar el último paso usado por usuario |
| Argon2 verifica con la transacción abierta (unos 50 ms) | `dominio/cuentas/servicio.rs:169` | Bajo; crece con la carga de inicios de sesión | Separar lectura y verificación |
| Cada request privado abre una transacción solo para validar la sesión | `src/sesion.rs` | Bajo ahora; visible en k6 con 1000 VU | Caché de permisos por rol |
| Worker dentro del proceso de la API | `main.rs` | Bajo | Separarlo cuando crezca la cola |
| Zona horaria fija UTC−6 | `dominio/pagos/recibo.rs:26` | Bajo (México ya no tiene horario de verano) | Aceptable |
| Glifos del mapa desde `demotiles.maplibre.org`, un servidor de demostración | `components/mapa/estilo.ts` | Medio: si cae, desaparecen las etiquetas del mapa | Servir los glifos desde Caddy o desde Martin |
| `SESION_SECRETO` está en `.env.example` y `PLAN.md`, pero ningún código lo lee | `.env.example:58` | Ninguno; confunde | Quitarlo o documentar que la sesión es opaca |
| Revertir una imagen no revierte migraciones | ADR-0004 | Medio en despliegues con cambios de esquema | Migraciones compatibles hacia atrás (expandir y luego contraer) |
| Staging no cabe junto a producción (dos Caddy en 80/443) | `docs/despliegue.md` | Bajo | Proxy al frente u otra VPS |
| Pendientes funcionales | `PLAN.md` | — | SMS (Twilio), persona moral, CURP con RENAPO (proveedor sin elegir: Didit o Argos), e.firma, fase 10 de estrés, accesibilidad |
