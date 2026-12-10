# Plan de implementación

Cada fase termina con sus pruebas en verde, su documentación al día (skill `catastro-docs`) y un commit. Pídele a Claude Code: "Haz la fase N de PLAN.md" (sigue la skill `catastro-flujo`).

## Fase 0 · Repo y entorno local
### Backend ✔
- [x] `git init`, `.gitignore`, `.env.example` (plantilla de todos los ambientes) y `.env.test`
- [x] `docker-compose.yml`: `postgis/postgis:17-3.5` (volumen, healthcheck) y Martin (perfil `mapa`, solo capas públicas); archivos en Cloudflare R2 (ADR-0001) y correo con Resend (ADR-0002), sin contenedores
- [x] `Makefile` con ambientes `local | test | staging | produccion`: up, down, reiniciar, logs, ps, borrar, reconstruir, migrar, psql, dev, test, check, openapi, estres (k6), desplegar
- [x] Workspace Cargo con `crates/api` y `crates/core` (`crates/datagen` entra en la fase 1)
- [x] `Dockerfile` de la API (release, SQLX_OFFLINE) y `infra/docker-compose.despliegue.yml`; el binario migra con `catastro-api migrar`
- [x] utoipa + Swagger UI en `/api/v1/docs`; `docs/api/openapi.json` generado y verificado por prueba
- [x] `AppError` → `application/problem+json` (RFC 9457) con `campos`; request-id v7, CORS, límite de cuerpo, timeout, tracing
- [x] UUID v7 en todo el esquema (función `uuidv7()` en 0001; PG17 no la trae)
- [x] Migración 0004: `auditoria.registro_solicitud` + middleware con patrón observer (`Auditor` → `ObservadorTracing`, `ObservadorBd`); la bitácora guarda `request_id`
- [x] Migración 0005: GRANT de `catastro_app` (sin ser dueño), `catastro_publico` y `catastro_martin`; roles creados por `infra/postgres/00_roles.sh`
- [x] Value object `Dinero` en `catastro-core`
- [x] k6: `tests/k6/catastro.js` con perfiles humo, carga, estrés, pico y resistencia (ERS §10.4)

### Lo que la web ya tiene en el back
- `make dev` (API :8080, worker de correo, Swagger en `/api/v1/docs`) y `make demo` (un usuario por rol, contraseña `demo-catastro-2026`)
- Cuentas: `POST /cuentas`, `POST /cuentas/verificar-correo`, `POST /cuentas/recuperar`, `POST /cuentas/restablecer`
- Sesión: `POST /sesiones`, `GET|DELETE /sesiones/actual`, `POST|PUT /sesiones/actual/totp`, `POST /sesiones/actual/segundo-factor`
- Rutas de la web que reciben enlaces de correo: `/verificar-correo?token=…` y `/restablecer?token=…`
- Errores `problem+json` con `campos` por formulario; cookie `catastro_sesion` (el proxy de Vite la deja same-origin)
- Correo con plantilla institucional (Resend) y archivos en R2: adaptadores probados contra los servicios reales
- [x] Verificar el dominio `pako.online` en Resend (registros DNS) para que salgan los correos

### Web
- [x] `apps/web` con Vite + React + TS + Tailwind 4 + shadcn/ui + bun
- [x] Zod, react-hook-form, orval (`bun run api:generar` → hooks de TanStack Query + esquemas Zod), `lib/entorno.ts` validado con Zod

- **Listo cuando:** `make dev` levanta todo y `/api/v1/salud/lista` responde 200 con la versión de PostGIS (✔); `bun dev` arranca (✔); `make check` corre además typecheck, `bun test`, build y verifica que el cliente de orval esté al día.

## Capa de dominio y orden de ataque

`catastro-core` ya declara entidades, máquinas de estado y puertos (traits) de cada módulo; la API los implementa uno por uno. Cada módulo se cierra igual: **puertos en core → adaptador Postgres (`infra/postgres`) → servicio → rutas + utoipa → pruebas de integración**, y no se abre el siguiente con el anterior en rojo.

- [x] Dominio base: `compartido`, `valores` (Dinero, Curp, Rfc, ClaveCatastral, Correo, Celular, Contrasena), `puertos`, `cuentas`, `tramites`, `documentos`, `pagos`, `predios` (30 pruebas)
- [x] 1. **Núcleo** (Fase 2–3): `Almacen` sobre `PgPool` con `set_config`, `RepoSesiones`, extractor de permisos, `RepoCuentas` + `HashContrasenas` (Argon2) + `Correos` (Resend) + `ValidadorCurp` (puerto; el adaptador RENAPO va en RF-CTA-05). Prueba: RLS ciudadano vs VEN, bloqueo al 5.º intento
- [x] 2. **Datos sintéticos** (Fase 1): `crates/datagen` usando los value objects de core (claves y CURP válidas)
- [x] 3. **Predios y vinculación** (Fase 4): `RepoPredios`, vincular por CURP/RFC + folio, mapa con martin (web hecha: mapa y Mis predios)
- [x] 4. **Trámites + documentos + worker** (Fase 6): `RepoTramites`, `RepoDocumentos`, `ColaTrabajo` y worker (`FOR UPDATE SKIP LOCKED`), `Almacenamiento` (R2), días hábiles
- [x] 5. **Pagos** (Fase 7): `RepoPagos`, `PasarelaPago` (Openpay sandbox + falso), webhook idempotente con re-consulta, recibo oficial
- [x] 6. **Emisión** (Fase 8): valuación en core, cédula DGCV-015, `Firmador` (Ed25519), PDF, verificador público
- [x] 7. **Recibos por vivienda** (Fase 5): CFE/CMAS
- [x] 8. **Editor y movimientos** (Fase 9): órdenes de trabajo, trazos, alta/baja/fusión/subdivisión con `predios::aplicar` (hechos: alta, fusión, subdivisión, baja y lotes en espiral RF-EDI-05; cambio de propietario RF-MOV-02 con plazo de oposición y controversia; cambio de zona de oficio por predio)
- [x] 9. **Estadísticas, administración y bitácora** (Fase 9) (administración, bitácora, estadísticas con CSV, PDF y mapa temático RF-EST-02)
- [x] 10. **Estrés y cierre** (Fase 10). Cerrada por decisión de Pako (2026-12-10) sin cumplir los umbrales de carga con 200 usuarios: ver [docs/pruebas-de-carga.md](docs/pruebas-de-carga.md)

## Fase 1 · Datos de prueba
- [x] Crate `crates/datagen` (`make datos`, idempotente, semilla 2026): cartografía real basada en el Marco Geoestadístico 2025 de INEGI (frentes, AGEBs, vialidades) con lotificación sintética completa del municipio (`LOTIFICAR=1`): 184,028 predios, 171,158 construcciones, 5,463 manzanas, 14,532 tramos de calle, 152 regiones y 30 colonias, con 141,701 personas en el padrón e historial predial.
- [x] Cuentas de demostración (`make demo`): usuarios por rol (ciu@demo con 3 predios, mor@demo con la notaría 7, y personal de ventanilla, editor, director, cajero, analista y administrador).
- [x] Proveedores CFE y CMAS, contratos y 12 meses de recibos para los predios del ciudadano demo
- [x] Llave Ed25519 de desarrollo (privada en `secrets/firma_dev.key`, pública registrada en `seguridad.llave_firma` por `infra/firma.rs`)
- **Listo cuando:** pruebas de las reglas espaciales (sin traslapes, superficie calculada, clave catastral generada) pasan con PostGIS real.

## Fase 2 · Núcleo de la API
- [x] `AppError` → `application/problem+json` (RFC 9457) con `campos`, configuración por entorno, tracing, CORS, límite de tamaño, request-id
- [x] Middleware de sesión + transacción por request con `set_config` de `app.usuario_id` y `app.rol`
- [x] RBAC: extractor `Sesion` + `exigir("recurso:accion:alcance")` leyendo `seguridad.rol_permiso` (semilla en 0006)
- [x] `catastro-core`: clave catastral y dígito verificador, carga canónica, firmar/verificar Ed25519 (con pruebas)
- **Listo cuando:** prueba de integración demuestra que un ciudadano NO ve predios ajenos (RLS) y un VEN sí.

## Fase 3 · Autenticación
- [x] Registro (CURP, correo, celular, contraseña ≥12 con Argon2id), verificación de correo con token de un uso
- [x] Login correo + contraseña, bloqueo tras intentos fallidos, sesión opaca en cookie HttpOnly + SameSite
- [x] Recuperar contraseña (enlace de 30 min, revoca sesiones); e.firma para personal (simulada) disponible como alternativa a TOTP (ver RF-46)
- [x] TOTP obligatorio para el personal (RF-CTA-08): enrolamiento, segundo factor por sesión, secreto cifrado AES-256-GCM
- [ ] Celular con código de 6 dígitos (Twilio con credenciales de prueba) y código en la recuperación (RF-CTA-04/07)
- [x] Persona moral con representante (RF-CTA-02)
- [ ] CURP contra RENAPO vía proveedor (RF-CTA-05) — **falta elegir proveedor: Didit o Argos**
- [x] Web: pantallas Login (plantilla SND) e Ingreso, registro, recuperación y segundo factor
- **Listo cuando:** Playwright hace registro → login → logout, y la prueba de "sin brincos" pasa.

## Fase 4 · Mapa y mis predios
- [x] `GET /api/v1/tiles/predios/{z}/{x}/{y}.mvt` con caché HTTP y RLS; Martin para capas públicas (municipio, regiones, colonias, manzanas, calles y etiquetas únicas).
- [x] Cartografía por niveles de zoom (RF-MAP-02): Municipio → Regiones (AGEB) → Colonias → Manzanas → Lotes individuales con su clave y uso (z ≥ 16.5).
- [x] `GET /api/v1/predios/mios` (v_mis_predios), `GET /api/v1/predios/{uuid}` (v_predio_ficha), `GET /api/v1/predios` (búsqueda).
- [x] Web: MapLibre con plano propio de INEGI y satelital alternativo, selección de predio, panel de ficha y visor municipal en `/personal/visor-catastral` para consulta integral del personal/director.
- **Listo cuando:** el ciudadano demo ve solo sus predios en el mapa y la ficha carga en < 150 ms p95 local.

## Fase 5 · Recibos por vivienda
- [x] `GET /api/v1/predios/{uuid}/recibos?servicio=luz|agua|predial` (v_recibos_predio, paginado)
- [x] `POST /api/v1/predios/{uuid}/contratos` (vincular servicio) y `POST .../recibos` (subir PDF a Cloudflare R2)
- [x] Importador de archivo de convenio (CSV) que crea `auditoria.lote_carga` + recibos (`POST /api/v1/recibos/convenio`, pantalla `/personal/recibos`)
- [x] Web: pantalla Recibos (selector de vivienda, 3 tarjetas, pestañas, historial) y sección en el panel del mapa
- **Listo cuando:** se ven luz, agua y predial del predio seleccionado y cada recibo muestra su origen.

## Fase 6 · Trámites y back office
- [x] Solicitud de cédula y no adeudo con carga de documentos (hash SHA-256)
- [x] Bandeja (v_bandeja) y revisión según plantilla SND back office: observaciones, aprobar, regresar
- [x] Bitácora encadenada por hash en cada cambio de estado
- **Listo cuando:** flujo ciudadano → ventanilla → observaciones → corrección → aprobado funciona de punta a punta.

## Fase 7 · Pagos con Openpay sandbox
- [x] Orden de pago con vigencia; cargo con tarjeta (Openpay.js + device session), SPEI y tienda
- [x] Webhook `POST /api/v1/openpay/webhook`: Basic Auth, re-consulta del cargo, idempotencia, `charge_pending` / 3DS (bandeja en `GET /api/v1/webhooks`; el worker re-consulta con `PasarelaPago` y el pago solo avanza; la orden pasa a pagada si el cargo la cubre exacto)
- [x] Al conciliar un cargo `completed` el trámite pasa a pagado y de ahí a «por autorizar»; el recibo oficial se encola en la misma transacción (`dominio/pagos/servicio.rs::pagar_orden`)
- [x] Recibo oficial al confirmarse el pago
- **Listo cuando:** pagos de prueba con las tarjetas sandbox de Openpay (aprobada, rechazada, 3DS) dejan estados correctos; reenviar el mismo webhook no duplica nada.

## Fase 8 · Documentos firmados y verificador
- [x] Generar PDF (cédula, no adeudo, recibo, orden de pago) con el formato del prototipo, marca de agua y QR (hechos los cuatro: cédula DGCV-015, no adeudo, recibo y orden de pago)
- [x] Insertar en `tramites.documento_emitido` con firma; el Director firma cédulas y constancias (`POST /tramites/{folio}/firmar`, valuación RF-TRA-06 en `catastro-core::emision`)
- [x] `GET /api/v1/verificar/{uuid}` público (rol `catastro_publico`): verifica firma y muestra estado efectivo; registra la consulta
- [x] Web: verificador móvil (`/verificar`, `/v/$uuid`)
- **Listo cuando:** un QR alterado se rechaza, uno vencido se marca vencido y uno sustituido lo indica.

## Fase 9 · Personal y extras
- [x] Editor cartográfico (EDI) con órdenes de trabajo: alta, fusión, subdivisión y baja; Terra Draw, tabla de vértices, autorizar/regresar
- [x] Visor cartográfico municipal para Director y personal con permisos (`/personal/visor-catastral`): exploración interactiva por niveles, clic en lote para desplegar la ficha catastral completa (titular, clave, dirección, superficie, avalúo, predial) y búsqueda integrada.
- [x] Estadísticas del Director (vista materializada por predio, filtros de zona y uso, CSV, PDF y mapa temático de cobertura por colonia RF-EST-02)
- [x] Roles personalizados (RF-ADM-01): creación y administración de roles con clave, herencia de base y asignación flexible de permisos (`0027_roles_personalizados.sql`).
- [x] Notificaciones por correo: aviso automático al solicitante cuando su trámite cambia de estado.
- [x] e.firma para personal (reto de un solo uso, firma en el navegador; la .key nunca se sube)
- [x] Administración de la cola de trabajos (ADM, `trabajo:administrar:todos`): `GET /api/v1/trabajos`, `GET /api/v1/trabajos/resumen`, reintentar y descartar fallidos (API y pantalla `/personal/trabajos`)

## Fase 10 · Pruebas de estrés y cierre
- [x] k6 (`tests/k6/`): tiles del mapa, ficha de predio, verificador público, webhook en ráfaga
- [x] Corrida de carga en staging documentada: [docs/pruebas-de-carga.md](docs/pruebas-de-carga.md) (#250). Los umbrales de la ERS aún no se cumplen con 200 usuarios (#265)
- [x] Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas
- [x] README con capturas y cómo correr todo

## Fase 11 · Roles de los BPMN (ERS §14.1, ADR-0006)
- [x] Migración: GES, AUT y MOR; conversión de cuentas y roles personalizados; permisos, RLS, `CHECK` y triggers (RF-ROL-01)
- [x] API y web con los roles nuevos: permisos, menús y cuentas demo
- [x] Separación de funciones con una prueba por rol (RF-ROL-02)
- **Listo cuando:** la migración corre desde cero y sobre una copia con cuentas viejas, y ningún rol ve o hace más que en la matriz.

## Fase 11b · Tres roles de personal (ADR-0007)
- [x] AUT y CAJ se retiran; DIR autoriza todo y GES propone discrepancias y cancelaciones (RF-ROL-01, 02, RF-PAG-11)

## Fase 12 · Cuentas y persona moral
- [x] Entrar y recuperar con correo, CURP o RFC; código por correo (RF-CTA-10, 11)
- [x] Cuentas separadas, registro de quien ya está en el padrón y reenvío del enlace (RF-CTA-12, 13, RF-VIN-05)
- [x] Persona moral: documentos, validación y acceso limitado (RF-MOR-01, 02)
- [x] Seguir un predio con autorización del dueño (RF-MOR-03)
- **Listo cuando:** las pruebas demuestran que sin folio, validación o autorización no se ve ningún predio ajeno.

## Fase 13 · Trámites y cobros
- [x] Casos, documentos solicitados, visitas y rechazos (RF-CAS-01 a 04)
- [x] Cobros propuestos y pago antes de trazar en alta, fusión y subdivisión (RF-COB-01, RF-MOV-08)
- [x] Cambio de propietario: sin bloqueo previo, 15 días, porcentajes, adeudo y accesos (RF-MOV-09, RF-MOV-11)
- [x] Cobro de la diferencia si el terreno mide más y devolución por Openpay (RF-MOV-08)
- [x] Bienes exentos (RF-MOV-10)
- [x] Aceptación de la constancia con código (RF-TRA-12)
- [x] Predios de otra persona (RF-MOR-04, 05)
- **Listo cuando:** un alta corre completa con Gestor, Director y pago en sandbox, incluida una devolución.

## Fase 14 · Predial
- [x] Predial en línea (RF-PAG-09)
- [x] Sin caja: el pago lo confirma Openpay y cancelar un recibo pide dos personas (RF-PAG-10, 11)
- **Listo cuando:** un predial pagado en línea queda abonado con su recibo, sin duplicarse.

## Fase 15 · Cartografía y valores
- [x] Importar KML y CSV con vista previa (RF-EDI-06)
- [x] Captura completa de la cédula (RF-TRA-11)
- [x] Propuestas de zonas y valores (RF-VAL-01)
- **Listo cuando:** un valor rechazado no cambia ningún avalúo y un archivo con traslapes no se guarda.

## Fase 16 · Retiros
- [x] Recibos de luz y agua (RF-RET-01), sin borrar datos históricos
- [x] Cambio de zona por predio (RF-RET-01), sin borrar datos históricos
- **Listo cuando:** no quedan rutas ni pantallas de lo retirado y el contrato está al día.

## Variables de entorno (.env.example)

```
DATABASE_URL=postgres://catastro_app:catastro@localhost:5432/catastro
DATABASE_URL_PUBLICO=postgres://catastro_publico:catastro@localhost:5432/catastro
OPENPAY_MERCHANT_ID=
OPENPAY_PRIVATE_KEY=
OPENPAY_PUBLIC_KEY=
OPENPAY_BASE_URL=https://sandbox-api.openpay.mx
OPENPAY_WEBHOOK_USER=
OPENPAY_WEBHOOK_PASSWORD=
FIRMA_LLAVE_PRIVADA_PATH=./secrets/firma_dev.key
FIRMA_KID=dev-2026-01
DOMINIO_VERIFICADOR=http://localhost:5173
SESION_SECRETO=
```
