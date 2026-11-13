---
name: catastro-backend
description: Convenciones del backend del Catastro (Rust, Axum 0.8, SQLx, PostgreSQL 17 + PostGIS, utoipa). Úsala al crear o modificar cualquier cosa bajo crates/ o db/migrations - módulos de dominio, endpoints, errores, RLS, permisos, OpenAPI/Swagger, integraciones (Openpay, almacenamiento, correo), registros o pruebas.
---

# Backend del Catastro

Reglas accionables. El porqué está en `docs/requerimientos/ERS.md` (secciones 4, 9 y 11) y en `docs/adr/`.

## Dónde va cada cosa

Rebanadas verticales: cada módulo de dominio trae sus rutas, lógica, tipos y SQL.

```
crates/core/                 catastro-core: clave catastral + dígito, CURP/RFC, valuación,
                             vigencias, JSON canónico y firmas Ed25519. SIN IO.
crates/api/src/
  main.rs, app.rs            arranque, router, AppState
  config.rs                  variables de entorno (.env)
  error.rs                   AppError -> problem+json
  sesion/                    sesión, transacción por request + set_config (RLS), RBAC
  dominio/<modulo>/
    mod.rs                   router del módulo
    rutas.rs                 handlers: extraen, llaman al servicio, responden. Sin SQL
    servicio.rs              reglas del caso de uso
    repo.rs                  ÚNICO lugar con SQL del módulo (sqlx::query!)
    modelo.rs                DTOs con #[derive(ToSchema)]
  integraciones/<servicio>/  trait + sandbox + falso (openpay, almacenamiento, correo)
  trabajos/                  worker: cola en Postgres con FOR UPDATE SKIP LOCKED
  openapi.rs                 ApiDoc de utoipa
crates/datagen/              generador de datos sintéticos
crates/api/tests/            integración contra PostGIS real en Docker
```

Módulos (por grupo de RF de la ERS): `cuentas` (CTA), `vinculacion` (VIN), `documentos` (DOC), `tramites` (TRA), `pagos` (PAG), `mapa` (MAP), `editor` (EDI), `movimientos` (MOV), `recibos`, `estadisticas` (EST), `administracion` (ADM), `verificador`.

- Capas: ruta → handler → servicio → repo. Los handlers no tocan SQL; los repos no conocen HTTP.
- Un módulo no importa el `repo` de otro. Lo que cruza dominios va en el servicio que lo orquesta, llamando a servicios.
- Lógica pura y compartible → `catastro-core`, con pruebas.
- Traits SOLO en `integraciones/` (Openpay, almacenamiento S3, correo), donde de verdad hay dos implementaciones (sandbox y falso). Nada de `Repository<T>` genérico.

## Idioma

Nombres en **español**, igual que la BD (`cartografia.predio`, `tramites.documento_emitido`): módulos, tipos, funciones, rutas y JSON. `serde(rename_all = "camelCase")` solo cambia mayúsculas. Comentarios en español, documentan el porqué y citan el RF (`/// RF-PAG-04: idempotente por transaction_id`).

## Base de datos y RLS

- Cada request abre transacción y ejecuta `SELECT set_config('app.usuario_id',$1,true), set_config('app.rol',$2,true)` antes de cualquier consulta. Nunca se consulta `cartografia.predio` sin eso.
- El rol de BD de la app (`catastro_app`) NO es dueño de las tablas. El verificador usa `catastro_publico`, que solo lee `tramites.v_verificador_publico`.
- Lecturas pesadas por vistas (`v_predio_ficha`, `v_mis_predios`, `v_bandeja`, `v_recibos_predio`). Materializadas: `auditoria.refrescar_vistas(grupo)`.
- Migraciones solo hacia adelante. **0001–0003 no se editan**; lo nuevo es 0004+. `cargo sqlx prepare` y `SQLX_OFFLINE` en CI.
- **UUID v7 en todo identificador UUID** (ordenable por tiempo, mejor para índices). En la BD el DEFAULT es `uuidv7()` (función de la migración 0004, PG17 no la trae nativa); en Rust `Uuid::now_v7()` (crate `uuid`, feature `v7`). Nunca `gen_random_uuid()` ni `Uuid::new_v4()` en código nuevo. Las PK internas siguen siendo `bigint identity`; el UUID es el identificador público.
- Dinero con `rust_decimal` (la BD usa `numeric(12,2)`), nunca `f64`. Fechas legales en `America/Mexico_City`; lo demás UTC.

## Endpoints

- REST bajo `/api/v1`, recursos en español y plural: `/predios`, `/tramites/{folio}`. Acciones como sustantivo: `POST /tramites/{folio}/observaciones`.
- Paginación por cursor. Filtros como query params.
- Cada endpoint declara su permiso (`RequierePermiso("tramite:emitir:todos")`) y tiene prueba de autorización por cada rol que lo usa.
- `Idempotency-Key` obligatorio en todo lo que cobre o emita.

## OpenAPI / Swagger

- Todo handler lleva `#[utoipa::path(...)]` con tag del módulo, permiso en la descripción y TODAS sus respuestas de error. Todo DTO lleva `ToSchema` con ejemplo.
- Swagger UI en `/api/v1/docs`; el JSON en `/api/v1/openapi.json`.
- `docs/api/openapi.json` se regenera (`cargo run -p catastro-api -- openapi > docs/api/openapi.json`) y se commitea con el cambio. Una prueba falla si está desactualizado.
- La especificación nunca se escribe a mano; el cliente TS se genera de ella.

## Errores

`application/problem+json` (RFC 9457): `type`, `title`, `status`, `detail`, `instance`, `traceId`, más la extensión `campos` (`{ "curp": "La CURP no es válida" }`) en `validacion-fallida` para pintar errores por campo.

Tipos estables: `validacion-fallida`, `no-autenticado`, `prohibido`, `no-encontrado`, `conflicto-estado`, `vencido`, `demasiadas-solicitudes`, `proveedor-no-disponible`, `interno`. Al cliente se le dice qué pasó y qué hacer; nunca mensajes de SQLx, tablas ni stacks. Sin `unwrap`/`expect` fuera de pruebas y arranque.

## Integraciones

- Openpay SOLO sandbox. Webhook: valida Basic Auth, re-consulta el cargo antes de cambiar estados, idempotente por `transaction_id`, maneja `charge_pending` (3DS). Nunca se guardan datos de tarjeta.
- Firmas Ed25519 sobre JSON canónico; llave privada fuera de la BD (`FIRMA_LLAVE_PRIVADA_PATH`), en la BD solo la pública.
- QR: `https://<DOMINIO_VERIFICADOR>/v/<uuid>?s=<firma base64url>`.
- Pruebas sin quemar sandboxes: respuestas grabadas en `tests/fixtures/`.

## Registros y salud

- Se registran identificadores, nunca contenido: prohibidos CURP, RFC, nombres, correos, teléfonos, tokens. `#[tracing::instrument(skip(pool, ...))]`.
- Métricas con la ruta como patrón (`/predios/{uuid}`), no el valor.
- `/api/v1/salud` no toca nada; `/api/v1/salud/lista` verifica la BD. Ninguno consulta Openpay.

## Pruebas

Toda prueba de un requisito lo nombra:
```rust
/// RF-VIN-02: un ciudadano no ve predios ajenos (RLS).
#[tokio::test]
async fn rf_vin_02_ciudadano_no_ve_predios_ajenos() { … }
```
Integración contra PostGIS real. `cargo fmt`, `clippy -D warnings` y `cargo test` en verde antes de commitear.

## Antipatrones

| No hagas | Por qué |
| --- | --- |
| SQL en handlers o servicios | Solo en `repo.rs` del módulo |
| Consultar sin `set_config` de RLS | Un ciudadano vería predios ajenos |
| Conectar la app con el dueño de las tablas | RLS no aplica al dueño |
| Editar 0001–0003 | Ya están validadas; se agrega 0004+ |
| `f64` para dinero | Descuadres de centavos |
| `gen_random_uuid()` o `Uuid::new_v4()` | Todo UUID es v7 |
| Escribir OpenAPI o tipos TS a mano | Se desincronizan; se generan |
| Traits para cosas con una sola implementación | Solo integraciones externas los llevan |
| Registrar structs con `?var` | Pueden traer datos personales |
| Health check que llama a Openpay | Una caída del proveedor tumba el contenedor |
| Cambiar estado por el webhook sin re-consultar | El webhook de Openpay no trae firma |
