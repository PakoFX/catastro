---
name: catastro-backend
description: Convenciones del backend del Catastro (Rust, Axum 0.8, SQLx 0.8, PostgreSQL 17 + PostGIS, utoipa 5). Úsala al crear o modificar cualquier cosa bajo crates/ o db/migrations - módulos de dominio, endpoints, transacciones, value objects, errores, RLS, permisos, auditoría, OpenAPI/Swagger, integraciones (Openpay, almacenamiento, correo), registros o pruebas.
---

# Backend del Catastro

Reglas accionables. El porqué está en `docs/requerimientos/ERS.md` (secciones 4, 9 y 11) y en `docs/adr/`.

## Dónde va cada cosa

Rebanadas verticales: cada módulo de dominio trae sus rutas, lógica, tipos y SQL.

```
crates/core/src/             catastro-core: dominio SIN IO
  compartido.rs              ErrorDominio, Rol, Permiso, Actor, Contexto, ids tipados
  valores/                   value objects: Dinero, Curp, Rfc, ClaveCatastral, Correo, Celular, Contrasena
  puertos.rs                 Almacen/Transaccion (una tx por trámite), ColaTrabajo (outbox), Reloj,
                             Aleatorio, HashContrasenas, ValidadorCurp, Correos, Almacenamiento, PasarelaPago, Firmador
  <modulo>.rs                entidades, máquina de estados y su trait Repo<Modulo> (cuentas, tramites,
                             documentos, pagos, predios…)
crates/api/src/
  main.rs, app.rs            arranque, router, AppState
  config.rs                  variables de entorno (.env)
  error.rs                   AppError -> problem+json
  sesion/                    sesión, transacción por trámite + set_config (RLS), RBAC
  auditoria/                 registro de solicitudes: Auditor (sujeto) + observadores
  dominio/<modulo>/
    mod.rs                   router del módulo
    rutas.rs                 handlers: extraen, llaman al servicio, responden. Sin SQL
    servicio.rs              reglas del caso de uso
    repo.rs                  ÚNICO lugar con SQL del módulo (sqlx::query!)
    modelo.rs                DTOs con #[derive(ToSchema)]
  infra/postgres/            impl de Almacen y de cada Repo<Modulo> sobre PgTransaction (sqlx::query!)
  infra/<servicio>.rs        impl de los puertos externos (openpay, r2, resend, renapo, argon2, ed25519)
  trabajos/                  worker: cola en Postgres con FOR UPDATE SKIP LOCKED
  openapi.rs                 ApiDoc de utoipa
crates/datagen/              generador de datos sintéticos
crates/api/tests/            integración contra PostGIS real en Docker
```

Módulos (por grupo de RF de la ERS): `cuentas` (CTA), `vinculacion` (VIN), `documentos` (DOC), `tramites` (TRA), `pagos` (PAG), `mapa` (MAP), `editor` (EDI), `movimientos` (MOV), `recibos`, `estadisticas` (EST), `administracion` (ADM), `verificador`.

- Capas: ruta → handler → servicio → repo. Los handlers no tocan SQL; los repos no conocen HTTP.
- Un módulo no importa el `repo` de otro. Lo que cruza dominios va en el servicio que lo orquesta, llamando a servicios.
- Lógica pura y compartible → `catastro-core`, con pruebas.
- Puertos (traits) los declara el dominio en `catastro-core`; los implementa `crates/api/src/infra/` y un doble falso en pruebas. Firmas con `impl Future<Output = ResultadoInfra<T>> + Send` (RPITIT); quien implementa escribe `async fn`. Nada de `Repository<T>` genérico: cada módulo pide solo los métodos que usa.
- Los `Repo…` los implementa la TRANSACCIÓN (`Almacen::Tx`), no el pool: así nadie consulta fuera de la tx del trámite. Un servicio es genérico sobre lo que necesita: `async fn caso<A: Almacen>(a: &A, ctx: &Contexto) where A::Tx: RepoTramites + ColaTrabajo`.
- Cada cambio de estado pasa por la función `aplicar`/`transicionar` del módulo en core (valida quién, separación de funciones y el par estado-evento). El repo solo persiste el resultado.
- Orden por módulo: puertos en core (con pruebas) → adaptador Postgres → servicio → rutas + utoipa → pruebas de integración.

## Transacciones: cada trámite, una transacción

Todo caso de uso que escribe (un trámite: solicitar cédula, aprobar documento, registrar pago, alta de predio…) corre **completo dentro de UNA transacción**: o pasa todo o no pasa nada.

1. `BEGIN` → `set_config('app.usuario_id')`, `set_config('app.rol')` y `set_config('app.request_id')` (con `true`: duran solo la transacción).
2. Todas las lecturas y escrituras del trámite, con la misma `&mut Transaction`. La bitácora (triggers) cae en la misma transacción.
3. `COMMIT` al final del servicio. Cualquier `?` antes suelta la transacción y hace rollback solo.

Reglas:
- La transacción se abre en el **servicio** (que es el dueño del caso de uso) y se pasa a los `repo` como `&mut PgConnection`. Los repos nunca hacen `begin` ni `commit`.
- **Correos**: siempre con `crate::correos::Plantilla` (identidad SND, logo en línea `cid:logo`, HTML + texto plano, leyenda académica). Un correo nuevo = una función en `correos.rs` que arma la plantilla; nunca HTML suelto en el servicio. Solo enlaces e identificadores, jamás CURP/RFC/datos del predio. Contrato real: `cargo test -p catastro-api contrato_resend -- --ignored`.
- **Nada externo con la transacción abierta** (Openpay, S3, correo, HTTP): se encola en `auditoria.cola_trabajo` DENTRO de la transacción (outbox) y el worker lo ejecuta después del commit. Así un rollback no deja un cobro hecho ni un correo mandado.
- Cambios de estado con bloqueo: `SELECT … FOR UPDATE` de la fila del trámite antes de validar la transición (evita dos aprobaciones simultáneas).
- Lecturas: también en transacción (corta, `READ ONLY`) para que `set_config` y RLS apliquen.
- Prueba obligatoria por trámite: si un paso intermedio falla, nada quedó escrito.

## Value objects: nada de primitivos sueltos

Un dato con reglas es un tipo, no un `String` ni un `f64`. Viven en `catastro-core`, con pruebas.

- `Dinero` (hecho): `Decimal` no negativo con máximo 2 decimales; `multiplicar` redondea a centavos; `centavos()` para Openpay; JSON como texto `"969.98"`. **Nunca `f64` para dinero**.
- Ya existen `Dinero`, `ClaveCatastral`, `Curp`, `Rfc`, `Correo`, `Celular`, `Contrasena`. Por hacer conforme se necesiten: `Superficie` (m², > 0), `Folio`.
- Constructor que valida y campos privados: si el valor existe, es válido ("parse, don't validate"). Sin setters.
- Los DTOs de entrada deserializan directo al value object (`#[serde(try_from = "...")]`): un valor inválido nunca llega al servicio y responde `422 validacion-fallida` con su campo.
- La conversión a tipos de BD (`Decimal`, `String`) ocurre solo en `repo.rs`.
- Igualdad por valor, `Copy` cuando son pequeños, `Display` con el formato es-MX.

## Auditoría

Dos niveles, unidos por `request_id`:
- `auditoria.bitacora`: QUÉ cambió en los datos. Triggers de BD, encadenada por hash, solo inserción. Lee `app.usuario_id` y `app.request_id` de la transacción.
- `auditoria.registro_solicitud`: QUIÉN pidió QUÉ y CUÁNDO. Middleware `auditar` con **patrón observer**: el `Auditor` (sujeto) notifica a cada `Observador` suscrito (`ObservadorTracing`, `ObservadorBd` que escribe en lotes por un canal). Un destino nuevo = implementar `Observador` y suscribirlo en `main.rs`; el middleware no se toca.
- El middleware de sesión inserta `Actor { usuario_id, rol }` en las extensiones de la respuesta para que el registro sepa quién fue.
- Solo identificadores: ruta como patrón (`/predios/{uuid}`), sin query string ni cuerpo. Ambas tablas son de solo inserción.

## Idioma

Nombres en **español**, igual que la BD (`cartografia.predio`, `tramites.documento_emitido`): módulos, tipos, funciones, rutas y JSON. `serde(rename_all = "camelCase")` solo cambia mayúsculas. Comentarios en español, documentan el porqué y citan el RF (`/// RF-PAG-04: idempotente por transaction_id`).

## Base de datos y RLS

- Cada request abre transacción y ejecuta `SELECT set_config('app.usuario_id',$1,true), set_config('app.rol',$2,true)` antes de cualquier consulta. Nunca se consulta `cartografia.predio` sin eso.
- El rol de BD de la app (`catastro_app`) NO es dueño de las tablas. El verificador usa `catastro_publico`, que solo lee `tramites.v_verificador_publico`.
- Lecturas pesadas por vistas (`v_predio_ficha`, `v_mis_predios`, `v_bandeja`, `v_recibos_predio`). Materializadas: `auditoria.refrescar_vistas(grupo)`.
- Migraciones solo hacia adelante. **Una migración aplicada no se edita**: lo nuevo va en la siguiente (hoy 0006+). `cargo sqlx prepare` y `SQLX_OFFLINE` en CI.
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
| Un trámite repartido en varias transacciones | Cada trámite es una sola transacción |
| Llamar a Openpay/S3/correo con la transacción abierta | Se encola en `cola_trabajo` (outbox) |
| `String`/`f64` para CURP, RFC, clave o dinero | Value object de `catastro-core` |
| Escribir al registro desde el middleware directamente | Se suscribe un `Observador` al `Auditor` |
| Consultar sin `set_config` de RLS | Un ciudadano vería predios ajenos |
| Conectar la app con el dueño de las tablas | RLS no aplica al dueño |
| Editar una migración aplicada | Se agrega la siguiente |
| `f64` para dinero | Descuadres de centavos |
| `gen_random_uuid()` o `Uuid::new_v4()` | Todo UUID es v7 |
| Escribir OpenAPI o tipos TS a mano | Se desincronizan; se generan |
| Traits fuera de `catastro-core::puertos`/`Repo…` | El dominio declara los puertos; la API solo los implementa |
| Cambiar un estado con un `UPDATE` directo | Pasa por `aplicar`/`transicionar` del dominio |
| Registrar structs con `?var` | Pueden traer datos personales |
| Health check que llama a Openpay | Una caída del proveedor tumba el contenedor |
| Cambiar estado por el webhook sin re-consultar | El webhook de Openpay no trae firma |
