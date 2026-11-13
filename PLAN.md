# Plan de implementación

Cada fase termina con sus pruebas en verde, su documentación al día (skill `catastro-docs`) y un commit. Pídele a Claude Code: "Haz la fase N de PLAN.md" (sigue la skill `catastro-flujo`).

## Fase 0 · Repo y entorno local
- [ ] `git init`, `.gitignore` (target, node_modules, .env, *.key, *.pem), `.env.example`
- [ ] `docker-compose.yml` en la raíz: `postgis/postgis:17-3.5` (volumen, healthcheck), `ghcr.io/maplibre/martin`, MinIO y Mailpit
- [ ] Workspace Cargo con `crates/api`, `crates/core`, `crates/datagen`; `apps/web` con Vite + React + TS + Tailwind 4 + shadcn/ui + pnpm
- [ ] utoipa + Swagger UI en `/api/v1/docs`; `docs/api/openapi.json` generado
- [ ] Web: Zod, react-hook-form, orval (`pnpm api:generar` → hooks de TanStack Query + esquemas Zod), `lib/entorno.ts` validado con Zod
- [ ] `sqlx migrate run` aplica 0001–0003 sin errores sobre PostGIS real
- [ ] Migración 0004: función `uuidv7()` y cambiar todos los `DEFAULT gen_random_uuid()` de 0001–0003 a `uuidv7()` (predio, sesion, cédula, constancia, recibo, documento_emitido…)
- [ ] Migración 0005: roles de BD `catastro_app` (sin ser dueño) y `catastro_publico` con sus GRANT (los comentados al final de 0002)
- **Listo cuando:** `docker compose up`, migraciones, `cargo run` y `pnpm dev` arrancan; `/api/v1/salud` responde 200 con versión de PostGIS.

## Fase 1 · Datos de prueba
- [ ] `crates/datagen` genera datos ficticios: colonias, manzanas y ~5,000 predios de Coatzacoalcos con geometría inventada pero válida, personas, usuarios de cada rol (CIU, NOT, VEN, EDI, DIR, CAJ, ANA, ADM)
- [ ] Proveedores CFE y CMAS, contratos y 12 meses de recibos para los predios del ciudadano demo; historial predial
- [ ] Llave Ed25519 de desarrollo generada por script (privada a `secrets/`, pública a `seguridad.llave_firma`)
- **Listo cuando:** pruebas de las reglas espaciales (sin traslapes, superficie calculada, clave catastral generada) pasan con PostGIS real.

## Fase 2 · Núcleo de la API
- [ ] `AppError` → `application/problem+json` (RFC 9457) con `campos`, configuración por entorno, tracing, CORS, límite de tamaño, request-id
- [ ] Middleware de sesión + transacción por request con `set_config` de `app.usuario_id` y `app.rol`
- [ ] RBAC: extractor `RequierePermiso("recurso:accion:alcance")` leyendo `seguridad.rol_permiso`
- [ ] `catastro-core`: clave catastral y dígito verificador, carga canónica, firmar/verificar Ed25519 (con pruebas)
- **Listo cuando:** prueba de integración demuestra que un ciudadano NO ve predios ajenos (RLS) y un VEN sí.

## Fase 3 · Autenticación
- [ ] Registro (CURP, correo, celular, contraseña ≥12 con Argon2id), verificación de correo con token de un uso
- [ ] Login correo + contraseña, bloqueo tras intentos fallidos, sesión opaca en cookie HttpOnly + SameSite
- [ ] Recuperar contraseña; e.firma para personal queda como fase 9
- [ ] Web: pantallas Login (plantilla SND) e Ingreso, con validación sin brincos
- **Listo cuando:** Playwright hace registro → login → logout, y la prueba de "sin brincos" pasa.

## Fase 4 · Mapa y mis predios
- [ ] `GET /api/v1/tiles/predios/{z}/{x}/{y}.mvt` con caché HTTP; Martin para capas públicas (colonias, calles)
- [ ] `GET /api/v1/predios/mios` (v_mis_predios), `GET /api/v1/predios/{uuid}` (v_predio_ficha)
- [ ] Web: MapLibre, selección de predio, panel de ficha
- **Listo cuando:** el ciudadano demo ve solo sus predios en el mapa y la ficha carga en < 150 ms p95 local.

## Fase 5 · Recibos por vivienda
- [ ] `GET /api/v1/predios/{uuid}/recibos?servicio=luz|agua|predial` (v_recibos_predio, paginado)
- [ ] `POST /api/v1/predios/{uuid}/contratos` (vincular servicio) y `POST .../recibos` (subir PDF a MinIO (S3))
- [ ] Importador de archivo de convenio (CSV) que crea `auditoria.lote_carga` + recibos
- [ ] Web: pantalla Recibos (selector de vivienda, 3 tarjetas, pestañas, historial) y sección en el panel del mapa
- **Listo cuando:** se ven luz, agua y predial del predio seleccionado y cada recibo muestra su origen.

## Fase 6 · Trámites y back office
- [ ] Solicitud de cédula y no adeudo con carga de documentos (hash SHA-256)
- [ ] Bandeja (v_bandeja) y revisión según plantilla SND back office: observaciones, aprobar, regresar
- [ ] Bitácora encadenada por hash en cada cambio de estado
- **Listo cuando:** flujo ciudadano → ventanilla → observaciones → corrección → aprobado funciona de punta a punta.

## Fase 7 · Pagos con Openpay sandbox
- [ ] Orden de pago con vigencia; cargo con tarjeta (Openpay.js + device session), SPEI y tienda
- [ ] Webhook `POST /api/v1/openpay/webhook`: Basic Auth, re-consulta del cargo, idempotencia, `charge_pending` / 3DS
- [ ] Recibo oficial al confirmarse el pago
- **Listo cuando:** pagos de prueba con las tarjetas sandbox de Openpay (aprobada, rechazada, 3DS) dejan estados correctos; reenviar el mismo webhook no duplica nada.

## Fase 8 · Documentos firmados y verificador
- [ ] Generar PDF (cédula, no adeudo, recibo, orden de pago) con el formato del prototipo, marca de agua y QR
- [ ] Insertar en `tramites.documento_emitido` con firma; el Director firma cédulas y constancias
- [ ] `GET /v/{uuid}?s=` público (rol `catastro_publico`): verifica firma y muestra estado efectivo; registra la consulta
- [ ] Web: verificador móvil
- **Listo cuando:** un QR alterado se rechaza, uno vencido se marca vencido y uno sustituido lo indica.

## Fase 9 · Personal y extras
- [ ] Editor cartográfico (EDI) con órdenes de trabajo, fusión y subdivisión
- [ ] Estadísticas del Director (vistas materializadas)
- [ ] e.firma para personal (validar .cer/.key en el cliente; nunca subir la .key)

## Fase 10 · Pruebas de estrés y cierre
- [ ] k6 (`tests/k6/`): tiles del mapa, ficha de predio, verificador público, webhook en ráfaga
- [ ] Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas
- [ ] README con capturas y cómo correr todo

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
