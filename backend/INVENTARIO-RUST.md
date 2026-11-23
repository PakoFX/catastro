# Inventario técnico para migrar el backend de Rust a C# (.NET 10)

> Generado por Gemini (agy, gemini-3.8-flash-high, modo plan de solo lectura) sobre el repo (rama feature/migracion-csharp). Secciones 1 a 5: texto de Gemini sin editar. Sección 6: Gemini no pudo producirla (permiso read_file denegado en modo headless); el listado lo generó Claude con grep. Las notas de verificación del puente van al final.

---

A continuación se presenta la **Parte A1 del inventario técnico de migración** del backend Rust/Axum hacia C# (.NET 10 / ASP.NET Core), cubriendo de manera exhaustiva todos los módulos de dominio bajo [crates/api/src/dominio/](../crates/api/src/dominio).

---

# Inventario Técnico de Migración: Módulos de Dominio (Parte A1)

> **Prefijo global de rutas**: Todas las rutas de la API se exponen bajo el prefijo `/api/v1` configurado en [crates/api/src/app.rs:82-95](../crates/api/src/app.rs#L82-L95).
> **Extractor de Permisos**: En Axum, el control de acceso se realiza mediante el extractor [Sesion](../crates/api/src/sesion.rs#L55) mediante llamadas explícitas a `s.exigir("permiso")` o validadores de rol/MFA (`s.exigir_personal()`), o bien autenticación HTTP Basic (`WebhookAutenticado`) o rutas públicas (que solo reciben `RequestId` o sin sesión).
> **Idempotency-Key**: El extractor `ClaveIdempotencia` ([crates/api/src/idempotencia.rs:26-45](../crates/api/src/idempotencia.rs#L26-L45)) valida y exige de forma estricta la cabecera HTTP `Idempotency-Key` (8 a 128 caracteres `[A-Za-z0-9_-]`).

---

## 1. Módulo `salud.rs`

Archivo fuente: [crates/api/src/dominio/salud.rs](../crates/api/src/dominio/salud.rs)

### 1.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/salud` | **Ninguno** (Público, sin sesión ni BD) | No | [salud.rs:34-40](../crates/api/src/dominio/salud.rs#L34-L40) |
| `GET` | `/api/v1/salud/lista` | **Ninguno** (Público, `State(AppState)`) | No | [salud.rs:43-63](../crates/api/src/dominio/salud.rs#L43-L63) |

### 1.2 Funciones de Servicio
No utiliza capa de servicio separada (`servicio.rs`); la lógica reside en los propios handlers:
- `vivo()`: Comprueba que el proceso responde y reporta versión de paquete.
- `lista(State(estado))`: Comprueba conectividad contra PostgreSQL y versión de la extensión PostGIS.

### 1.3 Archivos de Repo y Consultas SQL
- **Archivos de repo**: No tiene trait de repositorio en `infra/postgres/`.
- **Consultas SQL**: **1 consulta inline**:
  - `sqlx::query_scalar!("SELECT postgis_lib_version()")` en [salud.rs:51](../crates/api/src/dominio/salud.rs#L51).

### 1.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno**.

### 1.5 Dependencias de `crates/core`
- **Ninguna** (solo utilidades de error internas de `catastro-api`).

---

## 2. Módulo `verificador.rs`

Archivo fuente: [crates/api/src/dominio/verificador.rs](../crates/api/src/dominio/verificador.rs)

### 2.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/verificar/{uuid}` | **Ninguno** (Público; usa `pool_publico` con rol Postgres `catastro_publico`) | No | [verificador.rs:64-125](../crates/api/src/dominio/verificador.rs#L64-L125) |

### 2.2 Funciones de Servicio
Lógica contenida en el propio módulo:
- `verificar(State, Extensions, Path(uuid))`: Consulta el documento emitido en la vista pública, verifica criptográficamente la firma Ed25519 sobre el JSON canónico y registra la auditoría de verificación QR.
- `ip_anonima(ip)`: Ofuscación irreversible de IP mediante salt efímero + SHA-256 + fecha para métricas no rastreables ([verificador.rs:52-60](../crates/api/src/dominio/verificador.rs#L52-L60)).

### 2.3 Archivos de Repo y Consultas SQL
- **Archivos de repo**: Sin archivo separado; consultas directas contra `pool_publico`.
- **Consultas SQL**: **2 consultas inline**:
  - `SELECT ... FROM tramites.v_verificador_publico WHERE uuid_publico = $1` en [verificador.rs:77-83](../crates/api/src/dominio/verificador.rs#L77-L83).
  - `INSERT INTO auditoria.verificacion_qr (...) VALUES ($1, $2, $3, $4, $5)` en [verificador.rs:113-122](../crates/api/src/dominio/verificador.rs#L113-L122).

### 2.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno**.

### 2.5 Dependencias de `crates/core`
- `catastro_core::firmas` ([verificador.rs:11](../crates/api/src/dominio/verificador.rs#L11)): `firmas::verificar`, struct `CargaFirmada` y su serialización canónica `canonica()`.

---

## 3. Módulo `administracion`

Archivos fuente:
- [crates/api/src/dominio/administracion/mod.rs](../crates/api/src/dominio/administracion/mod.rs)
- [crates/api/src/dominio/administracion/servicio.rs](../crates/api/src/dominio/administracion/servicio.rs)

### 3.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/usuarios` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:71-89](../crates/api/src/dominio/administracion/mod.rs#L71-L89) |
| `POST` | `/api/v1/usuarios` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:114-152](../crates/api/src/dominio/administracion/mod.rs#L114-L152) |
| `GET` | `/api/v1/usuarios/{id}` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:92-110](../crates/api/src/dominio/administracion/mod.rs#L92-L110) |
| `PUT` | `/api/v1/usuarios/{id}/rol` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:156-177](../crates/api/src/dominio/administracion/mod.rs#L156-L177) |
| `POST` | `/api/v1/usuarios/{id}/bloquear` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:181-203](../crates/api/src/dominio/administracion/mod.rs#L181-L203) |
| `POST` | `/api/v1/usuarios/{id}/desbloquear` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:207-222](../crates/api/src/dominio/administracion/mod.rs#L207-L222) |
| `DELETE` | `/api/v1/usuarios/{id}/totp` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:226-241](../crates/api/src/dominio/administracion/mod.rs#L226-L241) |
| `GET` | `/api/v1/roles` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:244-256](../crates/api/src/dominio/administracion/mod.rs#L244-L256) |
| `POST` | `/api/v1/roles` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:260-275](../crates/api/src/dominio/administracion/mod.rs#L260-L275) |
| `DELETE` | `/api/v1/roles/{clave}` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:279-294](../crates/api/src/dominio/administracion/mod.rs#L279-L294) |
| `GET` | `/api/v1/permisos` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:297-309](../crates/api/src/dominio/administracion/mod.rs#L297-L309) |
| `PUT` | `/api/v1/roles/{clave}/permisos` | `usuario:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:313-333](../crates/api/src/dominio/administracion/mod.rs#L313-L333) |
| `GET` | `/api/v1/bitacora` | `bitacora:leer:todos` (`s.exigir`) | No | [administracion/mod.rs:341-359](../crates/api/src/dominio/administracion/mod.rs#L341-L359) |
| `GET` | `/api/v1/bitacora/entidades` | `bitacora:leer:todos` (`s.exigir`) | No | [administracion/mod.rs:362-374](../crates/api/src/dominio/administracion/mod.rs#L362-L374) |
| `GET` | `/api/v1/bitacora/verificacion` | `bitacora:leer:todos` (`s.exigir`) | No | [administracion/mod.rs:378-395](../crates/api/src/dominio/administracion/mod.rs#L378-L395) |
| `GET` | `/api/v1/solicitudes` | `bitacora:leer:todos` (`s.exigir`) | No | [administracion/mod.rs:399-417](../crates/api/src/dominio/administracion/mod.rs#L399-L417) |
| `GET` | `/api/v1/tarifas` | `catalogo:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:425-447](../crates/api/src/dominio/administracion/mod.rs#L425-L447) |
| `POST` | `/api/v1/tarifas` | `catalogo:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:452-472](../crates/api/src/dominio/administracion/mod.rs#L452-L472) |
| `GET` | `/api/v1/tarifas/vigentes` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [administracion/mod.rs:475-485](../crates/api/src/dominio/administracion/mod.rs#L475-L485) |
| `GET` | `/api/v1/catalogos` | `catalogo:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:488-500](../crates/api/src/dominio/administracion/mod.rs#L488-L500) |
| `GET` | `/api/v1/catalogos/{clave}` | `catalogo:administrar:todos` (`s.exigir`) | No | [administracion/mod.rs:503-525](../crates/api/src/dominio/administracion/mod.rs#L503-L525) |
| `GET` | `/api/v1/panel/resumen` | Personal activo con MFA (`s.exigir_personal()`) | No | [administracion/mod.rs:534-550](../crates/api/src/dominio/administracion/mod.rs#L534-L550) |
| `POST` | `/api/v1/catalogos/dia_inhabil` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:580-596](../crates/api/src/dominio/administracion/mod.rs#L580-L596) |
| `DELETE` | `/api/v1/catalogos/dia_inhabil/{fecha}` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:600-616](../crates/api/src/dominio/administracion/mod.rs#L600-L616) |
| `POST` | `/api/v1/catalogos/tipo_documento` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:619-636](../crates/api/src/dominio/administracion/mod.rs#L619-L636) |
| `PUT` | `/api/v1/catalogos/tipo_documento/{clave}` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:639-656](../crates/api/src/dominio/administracion/mod.rs#L639-L656) |
| `PUT` | `/api/v1/catalogos/requisito_tramite` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:659-672](../crates/api/src/dominio/administracion/mod.rs#L659-L672) |
| `DELETE` | `/api/v1/catalogos/requisito_tramite/{tipo_tramite}/{documento}` | `catalogo:administrar:todos` (`editar` helper) | No | [administracion/mod.rs:688-710](../crates/api/src/dominio/administracion/mod.rs#L688-L710) |

### 3.2 Funciones de Servicio
Ubicadas en [crates/api/src/dominio/administracion/servicio.rs](../crates/api/src/dominio/administracion/servicio.rs):
- `listar_usuarios(a, ctx, f, p)`
- `detalle_usuario(a, ctx, id)`
- `cambiar_rol(a, ctx, id, clave)`
- `bloquear(a, ctx, id, motivo)`
- `desbloquear(a, reloj, ctx, id)`
- `reiniciar_totp(a, ctx, id)`
- `fijar_permisos(a, ctx, clave, permisos)`
- `rol_por_clave(tx, clave)` (privada)
- `crear_rol(a, ctx, nuevo, permisos)`
- `borrar_rol(a, ctx, clave)`
- `permisos(a, ctx)`
- `roles(a, ctx)`
- `bitacora(a, ctx, f, p)`
- `verificar_bitacora(a, ctx)`
- `entidades_bitacora(a, ctx)`
- `solicitudes(a, ctx, f, p)`
- `tarifas(a, ctx, tipo, vigentes_en, p)`
- `tarifas_vigentes(a, reloj, ctx)`
- `publicar_tarifa(a, ctx, nueva)`
- `catalogos(a, ctx)`
- `catalogo(a, ctx, c, p)`
- `panel(a, ctx, bloques)`
- `editar_catalogo(a, reloj, ctx, e)`

*(Nota: El endpoint `alta_personal` delega el registro al servicio `cuentas::alta_personal`).*

### 3.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/administracion.rs](../crates/api/src/infra/postgres/administracion.rs): Implementa `RepoAdministracion`, `RepoBitacora`, `RepoTarifas` y `RepoPanel` sobre `PgTx`. Contiene **~37 consultas SQL**.
- [crates/api/src/infra/postgres/catalogos.rs](../crates/api/src/infra/postgres/catalogos.rs): Implementa `RepoCatalogos` sobre `PgTx`. Contiene **6 consultas SQL**.
- **Total aproximado**: **~43 consultas SQL**.

### 3.4 Trabajos encolados en `auditoria.cola_trabajo`
- Al invocar `POST /api/v1/usuarios` (`alta_personal`): se delega a `cuentas::alta_personal`, encolando:
  - `Trabajo::EnviarCorreo(MensajeCorreo)`: Correo transaccional de invitación con enlace de 72 horas para fijar contraseña ([cuentas/servicio.rs:121-125](../crates/api/src/dominio/cuentas/servicio.rs#L121-L125)). Payload:
    ```json
    { "tipo": "enviar_correo", "para": "...", "asunto": "...", "html": "...", "texto": "..." }
    ```
- El resto de operaciones no encola jobs, sino que registra eventos en `auditoria.bitacora` mediante triggers y la llamada `tx.registrar_evento`.

### 3.5 Dependencias de `crates/core`
- `catastro_core::administracion`: `Catalogo`, `ConteoDia`, `ConteoEntidad`, `ConteoRolEstado`, `EstadoCuenta`, `EventoBitacora`, `FiltroBitacora`, `FiltroSolicitudes`, `FiltroUsuarios`, `Motivo`, `NuevaTarifa`, `NuevoRol`, `Objetivo`, `Pagina`, `Paginacion`, `PermisoDescrito`, `RepoAdministracion`, `RepoBitacora`, `RepoPanel`, `RepoTarifas`, `ResumenSolicitudes`, `RolConPermisos`, `Solicitud`, `TablaCatalogo`, `Tarifa`, `UsuarioDetalle`, `UsuarioResumen`, `VerificacionBitacora`, y funciones de validación puras (`validar_cambio_rol`, `validar_bloqueo`, `cambio_permisos`, etc.).
- `catastro_core::catalogos`: `DiaInhabil`, `RepoCatalogos`, `Requisito`, `TipoDocumento`, `puede_quitar_dia`.
- `catastro_core::cuentas`: `RepoSesiones`, `EstadoUsuario`.
- `catastro_core::tramites`: `TipoTramite`.
- `catastro_core::compartido`: `UsuarioId`, `Resultado`, `Contexto`, `ErrorDominio`, `Permiso`, `Rol`, `Actor`.
- `catastro_core::puertos`: `Almacen`, `Reloj`, `Transaccion`, `ResultadoInfra`, `ErrorInfra`, `Aleatorio`.

---

## 4. Módulo `cuentas`

Archivos fuente:
- [crates/api/src/dominio/cuentas/mod.rs](../crates/api/src/dominio/cuentas/mod.rs)
- [crates/api/src/dominio/cuentas/servicio.rs](../crates/api/src/dominio/cuentas/servicio.rs)

### 4.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `POST` | `/api/v1/cuentas` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [cuentas/mod.rs:37-66](../crates/api/src/dominio/cuentas/mod.rs#L37-L66) |
| `POST` | `/api/v1/cuentas/verificar-correo` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [cuentas/mod.rs:69-83](../crates/api/src/dominio/cuentas/mod.rs#L69-L83) |
| `POST` | `/api/v1/sesiones` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [cuentas/mod.rs:95-125](../crates/api/src/dominio/cuentas/mod.rs#L95-L125) |
| `GET` | `/api/v1/sesiones/actual` | Requiere sesión activa (`s: Sesion`) | No | [cuentas/mod.rs:128-142](../crates/api/src/dominio/cuentas/mod.rs#L128-L142) |
| `DELETE` | `/api/v1/sesiones/actual` | Requiere sesión activa (`s: Sesion`) | No | [cuentas/mod.rs:145-155](../crates/api/src/dominio/cuentas/mod.rs#L145-L155) |
| `POST` | `/api/v1/cuentas/recuperar` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [cuentas/mod.rs:158-179](../crates/api/src/dominio/cuentas/mod.rs#L158-L179) |
| `POST` | `/api/v1/cuentas/restablecer` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [cuentas/mod.rs:182-204](../crates/api/src/dominio/cuentas/mod.rs#L182-L204) |
| `POST` | `/api/v1/sesiones/actual/totp` | Requiere sesión activa (`s: Sesion`) | No | [cuentas/mod.rs:207-218](../crates/api/src/dominio/cuentas/mod.rs#L207-L218) |
| `PUT` | `/api/v1/sesiones/actual/totp` | Requiere sesión activa (`s: Sesion`) | No | [cuentas/mod.rs:221-236](../crates/api/src/dominio/cuentas/mod.rs#L221-L236) |
| `POST` | `/api/v1/sesiones/actual/segundo-factor` | Requiere sesión activa (`s: Sesion`) | No | [cuentas/mod.rs:240-252](../crates/api/src/dominio/cuentas/mod.rs#L240-L252) |

### 4.2 Funciones de Servicio
Ubicadas en [crates/api/src/dominio/cuentas/servicio.rs](../crates/api/src/dominio/cuentas/servicio.rs):
- `registrar(puertos, ctx, registro)`
- `alta_personal(puertos, ctx, registro, clave_rol)`
- `verificar_correo(almacen, reloj, ctx, token)`
- `iniciar_sesion(almacen, hash, reloj, ctx, correo, contrasena)`
- `cerrar_sesion(almacen, ctx, sesion_id)`
- `solicitar_recuperacion(puertos, ctx, correo)`
- `restablecer(puertos, ctx, token, contrasena)`
- `iniciar_totp(almacen, ctx, usuario_id)`
- `confirmar_totp(almacen, totp, reloj, ctx, sesion_id, secreto, codigo)`
- `verificar_segundo_factor(almacen, totp, reloj, ctx, sesion_id, codigo)`
- `unix(reloj)` (privada)

### 4.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/cuentas.rs](../crates/api/src/infra/postgres/cuentas.rs): Implementa `RepoCuentas` sobre `PgTx`. Contiene **12 consultas SQL**.
- [crates/api/src/infra/postgres/sesiones.rs](../crates/api/src/infra/postgres/sesiones.rs): Implementa `RepoSesiones` sobre `PgTx`. Contiene **7 consultas SQL**.
- **Total aproximado**: **~19 consultas SQL**.

### 4.4 Trabajos encolados en `auditoria.cola_trabajo`
- `registrar`: Encola `Trabajo::EnviarCorreo` con enlace de verificación de 24h ([cuentas/servicio.rs:63](../crates/api/src/dominio/cuentas/servicio.rs#L63)).
- `alta_personal`: Encola `Trabajo::EnviarCorreo` con enlace de invitación de 72h ([cuentas/servicio.rs:121](../crates/api/src/dominio/cuentas/servicio.rs#L121)).
- `solicitar_recuperacion`: Encola `Trabajo::EnviarCorreo` con enlace de restablecimiento de 30 min ([cuentas/servicio.rs:234](../crates/api/src/dominio/cuentas/servicio.rs#L234)).
- Payload JSON común:
  ```json
  {
    "tipo": "enviar_correo",
    "para": "<email>",
    "asunto": "<asunto>",
    "html": "<html>...</html>",
    "texto": "<texto_plano>"
  }
  ```

### 4.5 Dependencias de `crates/core`
- `catastro_core::cuentas`: `EstadoUsuario`, `NuevaCuenta`, `PropositoToken`, `RepoCuentas`, `RepoSesiones`, `Usuario`, `Sesion`.
- `catastro_core::administracion`: `RepoAdministracion`.
- `catastro_core::compartido`: `Resultado`, `UsuarioId`, `PersonaId`, `Contexto`, `Rol`, `Actor`, `Permiso`, `ErrorDominio`.
- `catastro_core::puertos`: `Aleatorio`, `Almacen`, `ColaTrabajo`, `ErrorInfra`, `HashContrasenas`, `Reloj`, `Trabajo`, `Transaccion`, `MensajeCorreo`.
- `catastro_core::valores`: `Contrasena`, `Correo`, `Curp`.

---

## 5. Módulo `estadisticas`

Archivo fuente: [crates/api/src/dominio/estadisticas/mod.rs](../crates/api/src/dominio/estadisticas/mod.rs)

### 5.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/estadisticas/servicios` | `estadistica:ver:todos` (`s.exigir`) | No | [estadisticas/mod.rs:152-169](../crates/api/src/dominio/estadisticas/mod.rs#L152-L169) |
| `GET` | `/api/v1/estadisticas/servicios/csv` | `estadistica:ver:todos` (`s.exigir`) | No | [estadisticas/mod.rs:199-227](../crates/api/src/dominio/estadisticas/mod.rs#L199-L227) |
| `GET` | `/api/v1/estadisticas/servicios/pdf` | `estadistica:ver:todos` (`s.exigir`) | No | [estadisticas/mod.rs:230-264](../crates/api/src/dominio/estadisticas/mod.rs#L230-L264) |

### 5.2 Funciones de Servicio
Definidas en [crates/api/src/dominio/estadisticas/mod.rs](../crates/api/src/dominio/estadisticas/mod.rs):
- `reporte(almacen, ctx, filtro)` ([mod.rs:139-148](../crates/api/src/dominio/estadisticas/mod.rs#L139-L148)): Inicia transacción y obtiene datos agregados de servicios.
- `csv(r)` ([mod.rs:181-196](../crates/api/src/dominio/estadisticas/mod.rs#L181-L196)): Serializador RFC 4180 de cobertura por colonia con BOM UTF-8.
- `datos_pdf(r, filtro, ahora)` ([mod.rs:267-295](../crates/api/src/dominio/estadisticas/mod.rs#L267-L295)): Mapeo de datos para render Typst en hilo bloqueante.
- `celda(t)` (privada, escape CSV).

### 5.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/estadisticas.rs](../crates/api/src/infra/postgres/estadisticas.rs): Implementa `RepoEstadisticas` sobre `PgTx`.
- **Consultas SQL**: **2 consultas complejas**:
  1. Agregación de servicios por colonia sobre la vista materializada `cartografia.mv_servicios_predio` ([estadisticas.rs:24-33](../crates/api/src/infra/postgres/estadisticas.rs#L24-L33)).
  2. CTE y unnest para ranking de calles bajo umbral sobre `cartografia.mv_servicios_predio` ([estadisticas.rs:35-49](../crates/api/src/infra/postgres/estadisticas.rs#L35-L49)).

### 5.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno**.

### 5.5 Dependencias de `crates/core`
- `catastro_core::estadisticas`: `FiltroServicios`, `RepoEstadisticas`, `ReporteServicios`, `Servicio`, `UMBRAL_CALLE`, `CalleServicios`, `Cobertura`, `CoberturaColonia`.
- `catastro_core::puertos`: `Almacen`, `Transaccion`, `ResultadoInfra`.
- `catastro_core::compartido`: `Contexto`, `ErrorDominio`.

---

## 6. Módulo `ordenes`

Archivos fuente:
- [crates/api/src/dominio/ordenes/mod.rs](../crates/api/src/dominio/ordenes/mod.rs)
- [crates/api/src/dominio/ordenes/servicio.rs](../crates/api/src/dominio/ordenes/servicio.rs)
- [crates/api/src/dominio/ordenes/propiedad.rs](../crates/api/src/dominio/ordenes/propiedad.rs)
- [crates/api/src/dominio/ordenes/zona.rs](../crates/api/src/dominio/ordenes/zona.rs)

### 6.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `POST` | `/api/v1/tramites/alta` | `tramite:solicitar:propios` / `tramite:solicitar:instrumento` (`exigir_alguno`) | No | [ordenes/mod.rs:54-82](../crates/api/src/dominio/ordenes/mod.rs#L54-L82) |
| `POST` | `/api/v1/tramites/movimiento` | `tramite:solicitar:propios` / `tramite:solicitar:instrumento` (`exigir_alguno`) | No | [ordenes/mod.rs:87-107](../crates/api/src/dominio/ordenes/mod.rs#L87-L107) |
| `GET` | `/api/v1/ordenes-trabajo` | `predio:trazar:ot`, `movimiento:autorizar:todos` u `ot:abrir:todos` (`exigir_alguno`) | No | [ordenes/mod.rs:111-129](../crates/api/src/dominio/ordenes/mod.rs#L111-L129) |
| `GET` | `/api/v1/ordenes-trabajo/{id}` | `predio:trazar:ot`, `movimiento:autorizar:todos` u `ot:abrir:todos` (`exigir_alguno`) | No | [ordenes/mod.rs:132-150](../crates/api/src/dominio/ordenes/mod.rs#L132-L150) |
| `POST` | `/api/v1/ordenes-trabajo/{id}/validar` | `predio:trazar:ot` (`s.exigir`) | No | [ordenes/mod.rs:154-174](../crates/api/src/dominio/ordenes/mod.rs#L154-L174) |
| `PUT` | `/api/v1/ordenes-trabajo/{id}/trazo` | `predio:trazar:ot` (`s.exigir`) | No | [ordenes/mod.rs:178-201](../crates/api/src/dominio/ordenes/mod.rs#L178-L201) |
| `DELETE` | `/api/v1/ordenes-trabajo/{id}/trazo` | `predio:trazar:ot` (`s.exigir`) | No | [ordenes/mod.rs:204-223](../crates/api/src/dominio/ordenes/mod.rs#L204-L223) |
| `POST` | `/api/v1/ordenes-trabajo/{id}/enviar` | `predio:trazar:ot` (`s.exigir`) | No | [ordenes/mod.rs:226-243](../crates/api/src/dominio/ordenes/mod.rs#L226-L243) |
| `POST` | `/api/v1/ordenes-trabajo/{id}/autorizar` | `movimiento:autorizar:todos` con MFA (`s.exigir`) | No | [ordenes/mod.rs:248-267](../crates/api/src/dominio/ordenes/mod.rs#L248-L267) |
| `POST` | `/api/v1/ordenes-trabajo/{id}/regresar` | `movimiento:autorizar:todos` (`s.exigir`) | No | [ordenes/mod.rs:270-292](../crates/api/src/dominio/ordenes/mod.rs#L270-L292) |
| `POST` | `/api/v1/tramites/cambio-propietario` | `tramite:solicitar:propios` (`s.exigir`) | No | [propiedad.rs:225-243](../crates/api/src/dominio/ordenes/propiedad.rs#L225-L243) |
| `GET` | `/api/v1/predios/mios/oposiciones` | `predio:ver:propios` (`s.exigir`) | No | [propiedad.rs:247-268](../crates/api/src/dominio/ordenes/propiedad.rs#L247-L268) |
| `POST` | `/api/v1/tramites/{folio}/oposicion` | `predio:ver:propios` (`s.exigir`) | No | [propiedad.rs:273-294](../crates/api/src/dominio/ordenes/propiedad.rs#L273-L294) |
| `POST` | `/api/v1/ordenes-trabajo/{id}/controversia` | `controversia:resolver:todos` (`s.exigir`) | No | [propiedad.rs:299-324](../crates/api/src/dominio/ordenes/propiedad.rs#L299-L324) |
| `POST` | `/api/v1/ordenes-trabajo/cambio-zona` | `ot:abrir:todos` (`s.exigir`) | No | [zona.rs:110-128](../crates/api/src/dominio/ordenes/zona.rs#L110-L128) |

### 6.2 Funciones de Servicio
En [ordenes/servicio.rs](../crates/api/src/dominio/ordenes/servicio.rs):
- `solicitar_alta(almacen, reloj, ctx, s)`
- `solicitar_movimiento(almacen, reloj, ctx, tipo, predios)`
- `poligono(vertices)`, `poligonos(lotes)` (conversión y cierre GeoJSON)
- `validar_en(tx, d, lotes)` (privada)
- `listar(almacen, ctx, estados)`
- `detalle(almacen, ctx, id)`
- `validar(almacen, ctx, id, lotes)`
- `con_ot(almacen, ctx, id, evento, antes)` (transaccional de orden de trabajo)
- `trazar(almacen, ctx, id, lotes)`
- `descartar(almacen, ctx, id)`
- `enviar(almacen, ctx, id)`
- `regresar(almacen, ctx, id, motivo)`
- `clave_para(tx, geojson)` (generador y verificador de clave catastral)
- `autorizar(almacen, ctx, id)` (alta, fusión, subdivisión, baja, cambio de zona/propietario)
- `firmar(tx, t, actor)` (privada)

En [ordenes/propiedad.rs](../crates/api/src/dominio/ordenes/propiedad.rs):
- `solicitar(almacen, reloj, ctx, clave)`
- `pendientes(almacen, ctx)`
- `oponerse_a(almacen, ctx, folio, motivo)`
- `resolver(almacen, ctx, id, a_favor, motivo)`

En [ordenes/zona.rs](../crates/api/src/dominio/ordenes/zona.rs):
- `abrir(almacen, reloj, ctx, c)`

### 6.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/ordenes.rs](../crates/api/src/infra/postgres/ordenes.rs): Implementa `RepoOrdenes` sobre `PgTx`. Contiene **~27 consultas SQL**.
- [crates/api/src/infra/postgres/propiedad.rs](../crates/api/src/infra/postgres/propiedad.rs): Implementa `RepoPropiedad` sobre `PgTx`. Contiene **~10 consultas SQL**.
- **Total aproximado**: **~37 consultas SQL**.

### 6.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno directamente** desde este módulo (la creación de trámites de alta/movimiento usa `RepoTramites::crear` el cual sí agenda el aviso correspondiente de trámite).

### 6.5 Dependencias de `crates/core`
- `catastro_core::ordenes`: `Anillo`, `Aplicado`, `CambioZona`, `DetalleOt`, `EstadoOt`, `EventoOt`, `OrdenTrabajo`, `PredioOt`, `PredioZona`, `RepoOrdenes`, `ResumenOt`, `RolOt`, `UbicacionClave`, `ValidacionOt`, `ValidacionTrazo`, `evaluar`.
- `catastro_core::propiedad`: `AFavor`, `Oposicion`, `OposicionPendiente`, `Opuesta`, `PredioCompra`, `RepoPropiedad`.
- `catastro_core::tramites`: `DetalleTramite`, `EventoTramite`, `NuevoTramite`, `PLAZO_DIAS_HABILES`, `RepoTramites`, `TipoTramite`, `Tramite`, `sumar_dias_habiles`.
- `catastro_core::predios`: `predios`, `EstadoPredio`, `EventoPredio`.
- `catastro_core::estadisticas`: `TipoZona`.
- `catastro_core::valores`: `ClaveCatastral`, `PartesClave`.
- `catastro_core::compartido`: `Actor`, `Contexto`, `ErrorDominio`, `PredioId`, `PersonaId`, `TramiteId`, `UsuarioId`, `Resultado`.
- `catastro_core::puertos`: `Almacen`, `Reloj`, `Transaccion`, `ResultadoInfra`.

---

## 7. Módulo `pagos`

Archivos fuente:
- [crates/api/src/dominio/pagos/mod.rs](../crates/api/src/dominio/pagos/mod.rs)
- [crates/api/src/dominio/pagos/servicio.rs](../crates/api/src/dominio/pagos/servicio.rs)
- [crates/api/src/dominio/pagos/recibo.rs](../crates/api/src/dominio/pagos/recibo.rs)

### 7.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `POST` | `/api/v1/openpay/webhook` | `WebhookAutenticado` (HTTP Basic Auth) | No | [pagos/mod.rs:86-127](../crates/api/src/dominio/pagos/mod.rs#L86-L127) |
| `GET` | `/api/v1/webhooks` | `webhook:leer:todos` (`s.exigir`) | No | [pagos/mod.rs:132-152](../crates/api/src/dominio/pagos/mod.rs#L132-L152) |
| `GET` | `/api/v1/tramites/{folio}/recibo` | `pago:pagar:propios` / `tramite:ver:todos` / `pago:conciliar:todos` | No | [pagos/mod.rs:169-192](../crates/api/src/dominio/pagos/mod.rs#L169-L192) |
| `GET` | `/api/v1/tramites/{folio}/orden-pago` | `pago:pagar:propios` / `tramite:ver:todos` / `pago:conciliar:todos` | No | [pagos/mod.rs:196-230](../crates/api/src/dominio/pagos/mod.rs#L196-L230) |
| `GET` | `/api/v1/tramites/{folio}/pago` | `pago:pagar:propios` / `tramite:ver:todos` / `pago:conciliar:todos` | No | [pagos/mod.rs:235-256](../crates/api/src/dominio/pagos/mod.rs#L235-L256) |
| `POST` | `/api/v1/tramites/{folio}/pagos` | `pago:pagar:propios` (`s.exigir`) | **SÍ** (`ClaveIdempotencia`) | [pagos/mod.rs:261-287](../crates/api/src/dominio/pagos/mod.rs#L261-L287) |
| `POST` | `/api/v1/tramites/{folio}/pagos/{openpay_id}/verificar` | `pago:pagar:propios` / `tramite:ver:todos` / `pago:conciliar:todos` | No | [pagos/mod.rs:344-362](../crates/api/src/dominio/pagos/mod.rs#L344-L362) |
| `GET` | `/api/v1/pagos/conciliacion` | `pago:conciliar:todos` (`s.exigir`) | No | [pagos/mod.rs:372-387](../crates/api/src/dominio/pagos/mod.rs#L372-L387) |
| `POST` | `/api/v1/pagos/conciliacion` | `pago:conciliar:todos` (`s.exigir`) | No | [pagos/mod.rs:390-406](../crates/api/src/dominio/pagos/mod.rs#L390-L406) |
| `POST` | `/api/v1/pagos/{pago_id}/resolucion` | `pago:conciliar:todos` (`s.exigir`) | No | [pagos/mod.rs:410-436](../crates/api/src/dominio/pagos/mod.rs#L410-L436) |

### 7.2 Funciones de Servicio
En [pagos/servicio.rs](../crates/api/src/dominio/pagos/servicio.rs):
- `recibir_evento(almacen, ctx, tipo, openpay_id, cuerpo)`
- `recibir_verificacion(almacen, ctx, codigo, cuerpo)`
- `listar_webhooks(almacen, ctx, pagina)`
- `conciliar_cargo(almacen, pasarela, ctx, openpay_id)`
- `pagar_orden(tx, pago_id, orden_id, cargo)` (privada)
- `tramite_visible(tx, folio)` (privada)
- `estado_pago(almacen, ctx, folio)`
- `pdf_recibo(almacen, archivos, ctx, folio)`
- `pdf_orden(almacen, ctx, url_publica, ahora, folio)`
- `pagar(almacen, pasarela, reloj, ctx, folio, metodo)`
- `verificar_pago(almacen, pasarela, ctx, folio, openpay_id)`
- `conciliacion_diaria(almacen, ctx)`
- `reporte_conciliacion(almacen, ctx)`
- `resolver_discrepancia(almacen, ctx, pago, nota)`

En [pagos/recibo.rs](../crates/api/src/dominio/pagos/recibo.rs):
- `emitir_recibo(almacen, firmador, archivos, url_publica, ctx, pago)` (generación Typst, firma Ed25519 y guardado)

### 7.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/pagos.rs](../crates/api/src/infra/postgres/pagos.rs): Implementa `RepoConciliacion`, `RepoPagos` y `RepoConciliacionDiaria` sobre `PgTx`. Contiene **~20 consultas SQL**.
- [crates/api/src/infra/postgres/recibos.rs](../crates/api/src/infra/postgres/recibos.rs): Implementa `RepoRecibos` (recibo oficial emitido) sobre `PgTx`. Contiene **~9 consultas SQL**.
- **Total aproximado**: **~29 consultas SQL**.

### 7.4 Trabajos encolados en `auditoria.cola_trabajo`
- `recibir_evento`: Encola `Trabajo::ConsultarCargo` al recibir evento nuevo del webhook ([pagos/servicio.rs:39](../crates/api/src/dominio/pagos/servicio.rs#L39)).
  ```json
  { "tipo": "consultar_cargo", "openpay_id": "<openpay_id>" }
  ```
- `pagar_orden`: Al completarse el pago y avanzar el trámite a autorización, encola `Trabajo::EmitirRecibo` ([pagos/servicio.rs:180](../crates/api/src/dominio/pagos/servicio.rs#L180)).
  ```json
  { "tipo": "emitir_recibo", "pago_id": 123 }
  ```

### 7.5 Dependencias de `crates/core`
- `catastro_core::pagos`: `CargoPasarela`, `CargoResumen`, `ClienteCargo`, `Concepto`, `CorridaConciliacion`, `DatosRecibo`, `Discrepancia`, `EstadoCargo`, `EstadoOrdenPago`, `EventoOrden`, `EventoWebhook`, `MetodoCargo`, `MetodoPago`, `NuevoRecibo`, `OrdenPago`, `PagoRegistrado`, `ReciboEmitido`, `RepoConciliacion`, `RepoConciliacionDiaria`, `RepoPagos`, `RepoRecibos`, `SolicitudCargo`, `monto_orden`, `order_id_intento`.
- `catastro_core::tramites`: `EstadoTramite`, `EventoTramite`, `RepoTramites`, `TipoTramite`, `Tramite`.
- `catastro_core::firmas`: `CargaFirmada`.
- `catastro_core::compartido`: `OrdenPagoId`, `PagoId`, `PredioId`, `Resultado`, `TramiteId`, `UsuarioId`, `WebhookId`, `Contexto`, `Dinero`, `ErrorDominio`, `Pagina`.
- `catastro_core::puertos`: `Almacen`, `ColaTrabajo`, `ErrorInfra`, `Firmador`, `PasarelaPago`, `Reloj`, `ResultadoInfra`, `Trabajo`, `Transaccion`.

---

## 8. Módulo `predios`

Archivos fuente:
- [crates/api/src/dominio/predios/mod.rs](../crates/api/src/dominio/predios/mod.rs)
- [crates/api/src/dominio/predios/servicio.rs](../crates/api/src/dominio/predios/servicio.rs)

### 8.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/predios/mios` | `predio:ver:propios` / `predio:ver:instrumento` (`exigir_alguno`) | No | [predios/mod.rs:68-80](../crates/api/src/dominio/predios/mod.rs#L68-L80) |
| `GET` | `/api/v1/predios/mios/geometria` | `predio:ver:propios` / `predio:ver:instrumento` (`exigir_alguno`) | No | [predios/mod.rs:83-100](../crates/api/src/dominio/predios/mod.rs#L83-L100) |
| `GET` | `/api/v1/predios` | `predio:ver:todos` (`s.exigir`) | No | [predios/mod.rs:111-133](../crates/api/src/dominio/predios/mod.rs#L111-L133) |
| `GET` | `/api/v1/predios/{uuid}` | `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios` | No | [predios/mod.rs:137-155](../crates/api/src/dominio/predios/mod.rs#L137-L155) |
| `GET` | `/api/v1/predios/{uuid}/geometria` | `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios` | No | [predios/mod.rs:159-178](../crates/api/src/dominio/predios/mod.rs#L159-L178) |
| `POST` | `/api/v1/predios/vincular` | `predio:vincular:propios` (`s.exigir`) | No | [predios/mod.rs:183-202](../crates/api/src/dominio/predios/mod.rs#L183-L202) |
| `GET` | `/api/v1/tiles/predios/{z}/{x}/{y}` | `predio:ver:todos`, `predio:ver:instrumento` o `predio:ver:propios` | No | [predios/mod.rs:208-264](../crates/api/src/dominio/predios/mod.rs#L208-L264) |
| `GET` | `/api/v1/colonias` | **Ninguno** (Público; extrae `RequestId(ctx)`) | No | [predios/mod.rs:266-277](../crates/api/src/dominio/predios/mod.rs#L266-L277) |

### 8.2 Funciones de Servicio
Ubicadas en [crates/api/src/dominio/predios/servicio.rs](../crates/api/src/dominio/predios/servicio.rs):
- `mios(almacen, ctx)`
- `ficha(almacen, ctx, uuid)`
- `buscar(almacen, ctx, filtro)`
- `geometrias(almacen, ctx, uuid)`
- `tesela(almacen, ctx, t)` (render MVT filtrado por RLS)
- `colonias(almacen, ctx)`
- `vincular(almacen, reloj, ctx, propietario, folio_recibo)`

### 8.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/predios.rs](../crates/api/src/infra/postgres/predios.rs): Implementa `RepoPredios` sobre `PgTx`.
- **Consultas SQL**: **12 consultas SQL**:
  - `mios`: `SELECT ... FROM cartografia.v_mis_predios`
  - `mio`: `SELECT ... FROM cartografia.v_mis_predios WHERE uuid_publico = ...`
  - `ficha`: `SELECT ... FROM cartografia.v_predio_ficha WHERE uuid_publico = $1`
  - `buscar`: 2 consultas (count + select paginado con ILIKE)
  - `geometrias`: `SELECT ... ST_AsGeoJSON(geom) ... FROM cartografia.predio`
  - `tesela`: `SELECT cartografia.mvt_predios($1, $2, $3)`
  - `colonias`: `SELECT ... ST_XMin/YMin/XMax/YMax ... FROM cartografia.colonia`
  - `para_vincular`: `SELECT ... FROM padron.predio_para_vincular($1, $2, $3)`
  - `vincular`: `INSERT INTO padron.predio_vinculado (...)`
  - `intentos_fallidos`: `SELECT count(*) FROM seguridad.intento_vinculacion`
  - `registrar_intento`: `INSERT INTO seguridad.intento_vinculacion (...)`

### 8.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno**.

### 8.5 Dependencias de `crates/core`
- `catastro_core::predios`: `Candidato`, `Colonia`, `FichaPredio`, `FiltroPredios`, `GeometriaPredio`, `IdPropietario`, `Pagina`, `PredioEncontrado`, `PredioMio`, `RepoPredios`, `Tesela`, `VENTANA_VINCULAR_MIN`, `puede_intentar_vincular`, `titular_con`.
- `catastro_core::valores`: `ClaveCatastral`, `Dinero`.
- `catastro_core::compartido`: `PersonaId`, `PredioId`, `UsuarioId`, `Contexto`, `Actor`, `Resultado`, `ErrorDominio`.
- `catastro_core::puertos`: `Almacen`, `Reloj`, `Transaccion`, `ResultadoInfra`, `ErrorInfra`.

---

## 9. Módulo `recibos`

Archivos fuente:
- [crates/api/src/dominio/recibos/mod.rs](../crates/api/src/dominio/recibos/mod.rs)
- [crates/api/src/dominio/recibos/servicio.rs](../crates/api/src/dominio/recibos/servicio.rs)

### 9.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/predios/{uuid}/recibos` | `predio:ver:propios`, `predio:ver:instrumento` o `predio:ver:todos` | No | [recibos/mod.rs:225-283](../crates/api/src/dominio/recibos/mod.rs#L225-L283) |
| `POST` | `/api/v1/predios/{uuid}/recibos` | `recibo:subir:propios` o `recibo:capturar:todos` (`multipart/form-data`) | No | [recibos/mod.rs:380-421](../crates/api/src/dominio/recibos/mod.rs#L380-L421) |
| `POST` | `/api/v1/predios/{uuid}/contratos` | `recibo:subir:propios` o `recibo:capturar:todos` (`exigir_alguno`) | No | [recibos/mod.rs:286-323](../crates/api/src/dominio/recibos/mod.rs#L286-L323) |
| `GET` | `/api/v1/predios/{uuid}/recibos/{id}/archivo` | `predio:ver:propios`, `predio:ver:instrumento` o `predio:ver:todos` | No | [recibos/mod.rs:424-456](../crates/api/src/dominio/recibos/mod.rs#L424-L456) |
| `POST` | `/api/v1/recibos/convenio` | `recibo:capturar:todos` (`s.exigir`, `multipart/form-data`) | No | [recibos/mod.rs:461-497](../crates/api/src/dominio/recibos/mod.rs#L461-L497) |

### 9.2 Funciones de Servicio
Ubicadas en [crates/api/src/dominio/recibos/servicio.rs](../crates/api/src/dominio/recibos/servicio.rs):
- `consultar(almacen, ctx, uuid, servicio, pagina)`
- `vincular(almacen, ctx, uuid, proveedor, cuenta, titular)`
- `subir(almacen, archivos, ctx, uuid, subida)` (carga de PDF/JPG a R2 y registro)
- `archivo(almacen, archivos, ctx, uuid, recibo)` (lectura de storage)
- `cargar_convenio(almacen, ctx, proveedor, archivo)` (procesamiento CSV de CFE/CMAS por lotes)
- `predio(tx, uuid)` (privada)
- `validar_subida(tx, uuid, contrato, datos)` (privada)

### 9.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/recibos_servicio.rs](../crates/api/src/infra/postgres/recibos_servicio.rs): Implementa `RepoRecibosServicio` sobre `PgTx`.
- **Consultas SQL**: **14 consultas SQL**:
  - `predio`: `SELECT predio_id FROM cartografia.predio WHERE uuid_publico = $1`
  - `contratos`: `SELECT ... FROM padron.contrato_servicio ... WHERE predio_id = $1`
  - `ultimos`: `SELECT DISTINCT ON (servicio) ... FROM padron.v_recibos_predio`
  - `recibos`: 2 consultas (count + select paginado sobre `padron.v_recibos_predio`)
  - `proveedor`: `SELECT ... FROM catalogo.proveedor_servicio`
  - `cuenta_valida`: `SELECT $2 ~ formato_cuenta ...`
  - `contrato_por_cuenta`: `SELECT ... FROM padron.contrato_servicio WHERE numero_cuenta = $2`
  - `vincular`: `INSERT INTO padron.contrato_servicio (...)`
  - `periodo_ocupado`: `SELECT EXISTS (... FROM padron.recibo_servicio WHERE periodo && daterange(...))`
  - `registrar`: `INSERT INTO padron.recibo_servicio (...)`
  - `lote_cargado`: `SELECT EXISTS (... FROM auditoria.lote_carga WHERE archivo_sha256 = $1)`
  - `crear_lote`: `INSERT INTO auditoria.lote_carga (...)`
  - `archivo`: `SELECT archivo_key FROM padron.v_recibos_predio WHERE recibo_servicio_id = $2`

### 9.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno**.

### 9.5 Dependencias de `crates/core`
- `catastro_core::recibos`: `Contrato`, `ContratoId`, `DatosRecibo`, `LoteId`, `NuevoRecibo`, `OrigenRecibo`, `Proveedor`, `Rechazo`, `Recibo`, `ReciboServicioId`, `RepoRecibosServicio`, `TipoServicio`, `leer_convenio`, `COLUMNAS_CONVENIO`.
- `catastro_core::documentos`: `extension`, `tipo_archivo`.
- `catastro_core::compartido`: `Pagina`, `PredioId`, `Resultado`, `Actor`, `Dinero`, `ErrorDominio`, `UsuarioId`.
- `catastro_core::puertos`: `Almacen`, `Transaccion`, `ResultadoInfra`, `ErrorInfra`.

---

## 10. Módulo `trabajos`

Archivos fuente:
- [crates/api/src/dominio/trabajos/mod.rs](../crates/api/src/dominio/trabajos/mod.rs)
- [crates/api/src/dominio/trabajos/servicio.rs](../crates/api/src/dominio/trabajos/servicio.rs)

### 10.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `GET` | `/api/v1/trabajos` | `trabajo:administrar:todos` (`s.exigir`) | No | [trabajos/mod.rs:34-58](../crates/api/src/dominio/trabajos/mod.rs#L34-L58) |
| `GET` | `/api/v1/trabajos/resumen` | `trabajo:administrar:todos` (`s.exigir`) | No | [trabajos/mod.rs:63-75](../crates/api/src/dominio/trabajos/mod.rs#L63-L75) |
| `POST` | `/api/v1/trabajos/{id}/reintentar` | `trabajo:administrar:todos` (`s.exigir`) | No | [trabajos/mod.rs:81-102](../crates/api/src/dominio/trabajos/mod.rs#L81-L102) |
| `POST` | `/api/v1/trabajos/{id}/descartar` | `trabajo:administrar:todos` (`s.exigir`) | No | [trabajos/mod.rs:108-130](../crates/api/src/dominio/trabajos/mod.rs#L108-L130) |

### 10.2 Funciones de Servicio
Ubicadas en [crates/api/src/dominio/trabajos/servicio.rs](../crates/api/src/dominio/trabajos/servicio.rs):
- `listar(almacen, ctx, filtro, pagina)`
- `contar(almacen, ctx)`
- `aplicar(almacen, ctx, id, accion)` (aplica `AccionTrabajo::Reintentar` o `AccionTrabajo::Descartar`)
- `accion_nombre(a)` (privada)

### 10.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/trabajos.rs](../crates/api/src/infra/postgres/trabajos.rs): Implementa `RepoTrabajos` sobre `PgTx`.
- **Consultas SQL**: **6 consultas SQL**:
  - `listar_trabajos`: 2 consultas (query con ventana `count(*) OVER ()` y query fallback de conteo) sobre `auditoria.v_trabajo`.
  - `contar_trabajos`: 1 consulta agregada `SELECT estado, count(*) FROM auditoria.v_trabajo GROUP BY estado`.
  - `trabajo_para_actualizar`: 1 consulta con bloqueo pesimista `SELECT v.estado FROM auditoria.v_trabajo v WHERE v.trabajo_id = (SELECT trabajo_id FROM auditoria.cola_trabajo WHERE trabajo_id = $1 FOR UPDATE)`.
  - `aplicar_trabajo`: 2 consultas (UPDATE para resetear `intentos = 0` en reintento, o UPDATE con `descartado_en` y `motivo_descarte` en descarte).

### 10.4 Trabajos encolados en `auditoria.cola_trabajo`
- **Ninguno** (este módulo administra los registros ya existentes en la tabla `auditoria.cola_trabajo`).

### 10.5 Dependencias de `crates/core`
- `catastro_core::trabajos`: `AccionTrabajo`, `EstadoTrabajo`, `FiltroTrabajos`, `RepoTrabajos`, `ResumenTrabajo`.
- `catastro_core::compartido`: `TrabajoId`, `UsuarioId`, `Resultado`, `Pagina`, `Contexto`, `ErrorDominio`.
- `catastro_core::puertos`: `Almacen`, `Transaccion`, `ResultadoInfra`, `ErrorInfra`.

---

## 11. Módulo `tramites`

Archivos fuente:
- [crates/api/src/dominio/tramites/mod.rs](../crates/api/src/dominio/tramites/mod.rs)
- [crates/api/src/dominio/tramites/servicio.rs](../crates/api/src/dominio/tramites/servicio.rs)
- [crates/api/src/dominio/tramites/emision.rs](../crates/api/src/dominio/tramites/emision.rs)

### 11.1 Tabla de Endpoints
| Método | Ruta Completa | Permiso Requerido / Extractor | Idempotency-Key | Ubicación |
|---|---|---|:---:|---|
| `POST` | `/api/v1/tramites` | `tramite:solicitar:propios` / `tramite:solicitar:instrumento` (`exigir_alguno`) | No | [tramites/mod.rs:74-94](../crates/api/src/dominio/tramites/mod.rs#L74-L94) |
| `GET` | `/api/v1/tramites/mios` | `tramite:solicitar:propios` / `tramite:solicitar:instrumento` (`exigir_alguno`) | No | [tramites/mod.rs:98-117](../crates/api/src/dominio/tramites/mod.rs#L98-L117) |
| `GET` | `/api/v1/tramites` | `tramite:ver:todos` (`s.exigir`) | No | [tramites/mod.rs:121-141](../crates/api/src/dominio/tramites/mod.rs#L121-L141) |
| `GET` | `/api/v1/tramites/{folio}` | `tramite:ver:todos` / `tramite:solicitar:propios` / `tramite:solicitar:instrumento` | No | [tramites/mod.rs:145-166](../crates/api/src/dominio/tramites/mod.rs#L145-L166) |
| `POST` | `/api/v1/tramites/{folio}/cancelar` | `tramite:solicitar:propios` / `tramite:solicitar:instrumento` (titular) | No | [tramites/mod.rs:170-192](../crates/api/src/dominio/tramites/mod.rs#L170-L192) |
| `POST` | `/api/v1/tramites/{folio}/documentos` | `documento:subir:propios` (`s.exigir`, `multipart/form-data`) | No | [tramites/mod.rs:200-236](../crates/api/src/dominio/tramites/mod.rs#L200-L236) |
| `POST` | `/api/v1/tramites/{folio}/documentos/{id}/revision` | `documento:revisar:todos` (`s.exigir`) | No | [tramites/mod.rs:240-278](../crates/api/src/dominio/tramites/mod.rs#L240-L278) |
| `GET` | `/api/v1/tramites/{folio}/documentos/{id}/archivo` | `tramite:ver:todos` / `tramite:solicitar:propios` / `tramite:solicitar:instrumento` | No | [tramites/mod.rs:281-313](../crates/api/src/dominio/tramites/mod.rs#L281-L313) |
| `POST` | `/api/v1/tramites/{folio}/firmar` | `cedula:firmar:todos` con MFA (`s.exigir`) | No | [tramites/mod.rs:320-340](../crates/api/src/dominio/tramites/mod.rs#L320-L340) |
| `POST` | `/api/v1/tramites/{folio}/regresar` | `cedula:firmar:todos` con MFA (`s.exigir`) | No | [tramites/mod.rs:344-368](../crates/api/src/dominio/tramites/mod.rs#L344-L368) |
| `GET` | `/api/v1/tramites/{folio}/documento-emitido` | `tramite:ver:todos` / `tramite:solicitar:propios` / `tramite:solicitar:instrumento` | No | [tramites/mod.rs:372-392](../crates/api/src/dominio/tramites/mod.rs#L372-L392) |
| `GET` | `/api/v1/tramites/{folio}/documento-emitido/pdf` | `tramite:ver:todos` / `tramite:solicitar:propios` / `tramite:solicitar:instrumento` | No | [tramites/mod.rs:394-421](../crates/api/src/dominio/tramites/mod.rs#L394-L421) |

### 11.2 Funciones de Servicio
En [tramites/servicio.rs](../crates/api/src/dominio/tramites/servicio.rs):
- `solicitar(almacen, reloj, ctx, tipo, predio)`
- `listar(almacen, ctx, filtro)`
- `detalle(almacen, ctx, folio)`
- `cancelar(almacen, ctx, folio)`
- `validar_subida(tx, actor, folio, clave)` (privada)
- `subir_documento(almacen, archivos, ctx, folio, clave, datos)`
- `revisar_documento(almacen, reloj, ctx, folio, documento, evento)`
- `archivo_documento(almacen, archivos, ctx, folio, documento)`

En [tramites/emision.rs](../crates/api/src/dominio/tramites/emision.rs):
- `firmar(almacen, ctx, folio)` (valida adeudo/requisitos, cambia estado a emitido y encola `EmitirDocumento`)
- `regresar(almacen, ctx, folio, motivo)`
- `documento(almacen, ctx, folio)`
- `pdf_documento(almacen, archivos, ctx, folio)`
- `formato(d, clave, folio, emitido, vigente_hasta, url, kid)` (privada, estructura JSON para Typst y valuación)
- `emitir_documento(almacen, firmador, archivos, url_publica, ctx, tramite)` (ejecutada por el worker de segundo plano)

### 11.3 Archivos de Repo y Consultas SQL
- [crates/api/src/infra/postgres/tramites.rs](../crates/api/src/infra/postgres/tramites.rs): Implementa `RepoTramites` sobre `PgTx`. Contiene **~14 consultas SQL**.
- [crates/api/src/infra/postgres/documentos.rs](../crates/api/src/infra/postgres/documentos.rs): Implementa `RepoDocumentos` sobre `PgTx`. Contiene **~6 consultas SQL**.
- [crates/api/src/infra/postgres/emision.rs](../crates/api/src/infra/postgres/emision.rs): Implementa `RepoEmision` sobre `PgTx`. Contiene **~10 consultas SQL**.
- **Total aproximado**: **~30 consultas SQL**.

### 11.4 Trabajos encolados en `auditoria.cola_trabajo`
- `crear` (al dar de alta una solicitud): encola `Trabajo::AvisarTramite` ([tramites.rs:84-91](../crates/api/src/infra/postgres/tramites.rs#L84-L91)):
  ```json
  { "tipo": "avisar_tramite", "tramite_id": 123, "estado": "recibido" }
  ```
- `guardar_estado` (al cambiar de estado en transiciones avisables cuando el actor no es el propio solicitante): encola `Trabajo::AvisarTramite` ([tramites.rs:165-172](../crates/api/src/infra/postgres/tramites.rs#L165-L172)):
  ```json
  { "tipo": "avisar_tramite", "tramite_id": 123, "estado": "<nuevo_estado>" }
  ```
- `firmar` (al autorizar el Director): encola `Trabajo::EmitirDocumento` ([tramites/emision.rs:82](../crates/api/src/dominio/tramites/emision.rs#L82)):
  ```json
  { "tipo": "emitir_documento", "tramite_id": 123 }
  ```

### 11.5 Dependencias de `crates/core`
- `catastro_core::tramites`: `DetalleTramite`, `EstadoTramite`, `EventoHistorial`, `EventoTramite`, `FiltroTramites`, `NuevoTramite`, `PLAZO_DIAS_HABILES`, `PredioParaTramite`, `RepoTramites`, `Requisito`, `ResumenTramite`, `TipoTramite`, `Tramite`, `sumar_dias_habiles`, `CambioEstado`.
- `catastro_core::documentos`: `CambioDocumento`, `Documento`, `DocumentoExpediente`, `EstadoDocumento`, `EventoDocumento`, `NuevoDocumento`, `RepoDocumentos`, `extension`, `puede_subir`, `situacion`, `tipo_archivo`.
- `catastro_core::emision`: `Construccion`, `DatosEmision`, `DocumentoTramite`, `EjercicioPredial`, `NuevaEmision`, `RepoEmision`.
- `catastro_core::firmas`: `CargaFirmada`.
- `catastro_core::ordenes`: `RepoOrdenes`.
- `catastro_core::propiedad`: `PLAZO_OPOSICION_DIAS_HABILES`, `RepoPropiedad`.
- `catastro_core::pagos`: `RepoRecibos`.
- `catastro_core::administracion`: `Pagina`.
- `catastro_core::compartido`: `Actor`, `DocumentoId`, `PersonaId`, `PredioId`, `Resultado`, `TramiteId`, `UsuarioId`, `Contexto`, `Dinero`, `ErrorDominio`.
- `catastro_core::puertos`: `Almacen`, `ColaTrabajo`, `ErrorInfra`, `Firmador`, `Reloj`, `ResultadoInfra`, `Trabajo`, `Transaccion`.

---

## 12. Resumen Cuantitativo del Dominio para Migración C#

| Módulo | Cantidad de Endpoints | Consultas SQL Aprox. | Trabajos Encolados (`cola_trabajo`) | Requiere `Idempotency-Key` |
|---|:---:|:---:|---|:---:|
| `salud.rs` | 2 | 1 | Ninguno | No |
| `verificador.rs` | 1 | 2 | Ninguno | No |
| `administracion` | 28 | 43 | `EnviarCorreo` (invitación personal) | No |
| `cuentas` | 10 | 19 | `EnviarCorreo` (verificación, invitación, recuperación) | No |
| `estadisticas` | 3 | 2 | Ninguno | No |
| `ordenes` | 15 | 37 | Ninguno | No |
| `pagos` | 10 | 29 | `ConsultarCargo`, `EmitirRecibo` | **SÍ** (`POST /tramites/{folio}/pagos`) |
| `predios` | 8 | 12 | Ninguno | No |
| `recibos` | 5 | 14 | Ninguno | No |
| `trabajos` | 4 | 6 | Ninguno (administra la cola) | No |
| `tramites` | 12 | 30 | `AvisarTramite`, `EmitirDocumento` | No |
| **TOTAL** | **98** | **~195** | **5 variantes de `Trabajo`** | **1 endpoint crítico** |

---

> Con este inventario exhaustivo de la **Parte A1**, quedan mapeados todos los endpoints REST, extractores de seguridad, encabezados obligatorios de idempotencia, métodos de servicio, repositorios de acceso a datos con sus conteos SQL, payloads de background jobs y dependencias de reglas puras de dominio.

---

# Plan de Migración de Backend Rust a C# (.NET 10 / ASP.NET Core)
## Inventario Técnico Exhaustivo — Parte B

---

# 2. `crates/core` (Dominio Puro sin I/O)

La capa `catastro-core` implementa la arquitectura de puertos y adaptadores (hexagonal): contiene lógica pura de negocio, máquinas de estado y value objects, sin llamadas a red, sin acceso a base de datos y sin reloj de sistema directo.

---

### 2.1. `crates/core/src/macros.rs`
- **Tipos y macros**:
  - Macro `enum_bd!`: Genera enums espejo de los tipos `ENUM` de PostgreSQL, implementando `as_str()`, `FromStr`, `Display`, la constante `TODOS: &'static [T]` y serialización/deserialización con `serde(rename_all = "snake_case")`.
  - Macro `id!`: Genera identificadores de clave primaria fuertemente tipados sobre `i64` (`#[serde(transparent)]`), para evitar mezclar identificadores entre entidades (p. ej. `PredioId` vs `TramiteId`).
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**: Garantiza correspondencia biunívoca entre strings de base de datos y variantes de enums en memoria.
- **Pruebas unitarias (`#[test]`)**: **0**.

---

### 2.2. `crates/core/src/compartido.rs`
- **Tipos**:
  - `UsuarioId`, `PersonaId`, `PredioId`, `TramiteId`, `DocumentoId`, `OrdenPagoId`, `PagoId`, `NotariaId`, `TrabajoId`, `WebhookId` (generados con `id!`).
  - `ErrorDominio` (enum): `Validacion { campo, mensaje }`, `NoEncontrado(&'static str)`, `TransicionInvalida { entidad, estado, evento }`, `NoAutenticado`, `Prohibido(&'static str)`, `SeparacionFunciones(&'static str)`, `Conflicto(String)`, `DemasiadosIntentos(&'static str)`, `Infra(ErrorInfra)`.
  - `Resultado<T>`: Alias `Result<T, ErrorDominio>`.
  - `Pagina` (struct): Manejo de paginación acotada (`pagina`, `por_pagina`).
  - `Rol` (enum vía `enum_bd!`): `Ciudadano => "CIU"`, `Notaria => "NOT"`, `Ventanilla => "VEN"`, `Editor => "EDI"`, `Director => "DIR"`, `Cajero => "CAJ"`, `Analista => "ANA"`, `Administrador => "ADM"`.
  - `Permiso` (struct): Cadena en formato tripartito `recurso:accion:alcance` (ej. `predio:leer:propios`).
  - `Actor` (struct): `usuario_id`, `persona_id`, `rol`.
  - `Contexto` (struct): `actor: Option<Actor>`, `request_id: Uuid`.
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**:
  - `Pagina`: Base 1. `por_pagina` se acota entre 1 y un máximo estricto de 100 (`Pagina::MAXIMO = 100`, default 20).
  - `Rol::es_personal()`: Devuelve `true` para todo rol que no sea `Ciudadano` ni `Notaria` (obliga segundo factor TOTP según RF-CTA-08).
  - `Permiso::from_str`: Exige exactamente 3 segmentos no vacíos separados por `:` (`recurso:accion:alcance`).
  - `Contexto::exigir_rol(roles)`: Valida pertenencia de rol y falla con `ErrorDominio::Prohibido` si no coincide.
- **Pruebas unitarias (`#[test]`)**: **3** (`pagina_acotada`, `permiso_ida_y_vuelta`, `roles_con_las_claves_de_la_bd`).

---

### 2.3. `crates/core/src/puertos.rs`
- **Tipos**:
  - `ErrorInfra` (struct): Envoltorio `Box<dyn std::error::Error + Send + Sync>`.
  - `ResultadoInfra<T>`: Alias `Result<T, ErrorInfra>`.
  - `Trabajo` (enum outbox): `EnviarCorreo(MensajeCorreo)`, `ValidarDocumento { documento_id }`, `ConsultarCargo { openpay_id }`, `EmitirDocumento { tramite_id }`, `Vencimientos`, `Conciliar`, `EmitirRecibo { pago_id }`, `AvisarTramite { tramite_id, estado }`.
  - `RespuestaRenapo` (enum): `Valida { nombre_completo }`, `NoEncontrada`.
  - `MensajeCorreo` (struct): `para`, `asunto`, `html`, `texto`.
  - Traits (puertos): `Almacen`, `Transaccion`, `ColaTrabajo`, `Reloj`, `Aleatorio`, `HashContrasenas`, `ValidadorCurp`, `Correos`, `Almacenamiento`, `PasarelaPago`, `Firmador`.
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**:
  - Unidad de trabajo atómica: Un trámite se procesa en una sola transacción (`Almacen::iniciar`).
  - Las operaciones externas (correo, pasarela de pago, almacenamiento de archivos, generación PDF) jamás se ejecutan dentro de la transacción de base de datos abierta; se encolan mediante el outbox (`ColaTrabajo::encolar`) hacia `auditoria.cola_trabajo`.
  - `Reloj::hoy()`: Calcula la fecha legal en Coatzacoalcos restando 6 horas fijas a UTC (`UTC−6` fijo, ya que México abolió el horario de verano en 2022).
- **Pruebas unitarias (`#[test]`)**: **0**.

---

### 2.4. `crates/core/src/cuentas.rs`
- **Tipos**:
  - `EstadoUsuario` (enum): `Pendiente => "pendiente"`, `Verificada => "verificada"`, `Bloqueada => "bloqueada"`, `Baja => "baja"`.
  - `Usuario` (struct): `id`, `persona_id`, `rol`, `correo`, `password_hash`, `estado`, `intentos_fallidos`, `bloqueado_hasta`, `tiene_totp`.
  - `NuevaPersonaFisica` (struct): `nombre`, `primer_apellido`, `segundo_apellido`, `curp`, `rfc`, `fecha_nacimiento`, `sexo`.
  - `NuevaCuenta` (struct): `persona`, `correo`, `celular`, `password_hash`, `rol`.
  - `PropositoToken` (enum): `VerificarCorreo`, `RecuperarPassword`.
  - `Sesion` (struct): `id: Uuid`, `usuario_id`, `ultimo_uso`, `expira`, `mfa_en`, `revocada`.
  - Traits: `RepoCuentas`, `RepoSesiones`.
  - Constantes: `MAX_INTENTOS = 5`, `MINUTOS_BLOQUEO = 15`, `MINUTOS_INACTIVIDAD = 30`, `HORAS_VERIFICAR_CORREO = 24`, `MINUTOS_RECUPERAR = 30`.
- **Máquinas de estado y transiciones**:
  - `Usuario::puede_intentar(ahora)`:
    - `EstadoUsuario::Baja` -> Error 403 (`"cuenta dada de baja"`).
    - `EstadoUsuario::Bloqueada` -> Error 403 (`"cuenta bloqueada por la administración"`).
    - `bloqueado_hasta > ahora` -> Error 403 (`"cuenta bloqueada temporalmente"`).
    - Otro estado -> `Ok(())`.
  - `Usuario::registrar_fallo(ahora)`: Incrementa `intentos_fallidos`. Al alcanzar o superar `MAX_INTENTOS` (5), fija `bloqueado_hasta = ahora + 15 min` y reinicia contador a 0.
  - `Usuario::registrar_exito()`: Reinicia `intentos_fallidos = 0` y `bloqueado_hasta = None`.
  - `Sesion::vigente(ahora)`: `!revocada && ahora < expira && (ahora - ultimo_uso) < 30 minutos`.
  - `Sesion::elevada(ahora)`: `mfa_en.is_some()` y `(ahora - mfa_en) < 30 minutos`.
- **Reglas de negocio**:
  - `NuevaPersonaFisica::nueva`: Nombre y primer apellido son obligatorios y se limpian en mayúsculas. Si se proporciona RFC, no puede ser de persona moral (debe tener 13 caracteres) y sus primeros 10 caracteres deben coincidir exactamente con los 10 primeros de la CURP. La fecha de nacimiento y el sexo se derivan directamente de la CURP.
  - El personal del Ayuntamiento (`rol.es_personal()`) siempre requiere MFA (`requiere_mfa() == true`).
- **Pruebas unitarias (`#[test]`)**: **3** (`bloqueo_al_quinto_fallo`, `persona_fisica_coherente`, `sesion_por_inactividad`).

---

### 2.5. `crates/core/src/predios.rs`
- **Tipos**:
  - `EstadoPredio` (enum): `EnTramite => "en_tramite"`, `Activo => "activo"`, `EnControversia => "en_controversia"`, `Baja => "baja"`.
  - `EventoPredio` (enum): `Autorizar`, `Oponerse`, `Resolver`, `DarDeBaja`.
  - `TipoRegistro` (enum): `Privado`, `DominioPublicoMunicipal`, `Ejido`, `Institucion`.
  - `TipoVinculo` (enum): `Propietario`, `Copropietario`, `Poseedor`.
  - `UsoPredio` (enum): `Habitacional`, `Comercial`, `Industrial`, `Indefinido`.
  - `TipoPredio` (enum): `Urbano`, `Suburbano`, `Rural`.
  - `Copropietario` (struct): `persona_id`, `nombre`, `porcion: Decimal`.
  - `IdPropietario` (enum): `Curp(Curp)`, `Rfc(Rfc)`.
  - `Candidato`, `PredioMio`, `FichaPredio`, `PredioEncontrado`, `GeometriaPredio`, `Colonia`, `Pagina<T>`, `FiltroPredios`, `Tesela`.
  - Trait: `RepoPredios`.
  - Constantes: `MAX_INTENTOS_VINCULAR = 5`, `VENTANA_VINCULAR_MIN = 60`.
- **Máquinas de estado y transiciones**:
  - Función `aplicar(estado: EstadoPredio, evento: EventoPredio, actor: Option<&Actor>) -> Resultado<EstadoPredio>`:
    - Control de acceso: Salvo para `EventoPredio::Oponerse`, el actor DEBE ser el `Rol::Director` (falla con 403 `Prohibido` en caso contrario).
    - `(EnTramite, Autorizar)` -> `Activo`
    - `(Activo, Oponerse)` -> `EnControversia`
    - `(EnControversia, Resolver)` -> `Activo`
    - `(Activo, DarDeBaja)` -> `Baja`
    - Cualquier otra combinación produce `ErrorDominio::TransicionInvalida`.
- **Reglas de negocio**:
  - `TipoRegistro::es_exento`: Todo tipo distinto de `Privado` es exento de pago predial (no genera orden de pago).
  - `titular_de`: Determina el titular principal seleccionando al copropietario con mayor porcentaje (en caso de empate, el primero). Si hay más copropietarios, añade sufijo: 1 extra -> `"NOMBRE y copropietario"`; >1 extra -> `"NOMBRE y copropietarios"`.
  - `puede_intentar_vincular`: Si los fallos dentro de la ventana de 60 minutos son `>= 5`, se bloquea devolviendo `DemasiadosIntentos` (código HTTP 429).
  - `Tesela::nueva`: Zoom máximo 22 (`z <= 22`). Coordenadas `x` e `y` deben ser menores estrictos que $2^z$.
- **Pruebas unitarias (`#[test]`)**: **3** (`estados_y_permisos`, `exentos_y_titular`, `teselas_filtros_e_intentos`).

---

### 2.6. `crates/core/src/tramites.rs`
- **Tipos**:
  - `TipoTramite` (enum): `Cedula => "cedula"`, `NoAdeudo => "no_adeudo"`, `Alta => "alta"`, `CambioPropietario => "cambio_propietario"`, `Fusion => "fusion"`, `Subdivision => "subdivision"`, `Baja => "baja"`, `CambioZona => "cambio_zona"`.
  - `EstadoTramite` (enum): `Recibido`, `EnRevision`, `Observaciones`, `PorPagar`, `Pagado`, `PorAutorizar`, `Emitido`, `Rechazado`, `Vencido`, `Cancelado`.
  - `EventoTramite` (enum): `DocumentosCompletos`, `Observar`, `Corregir`, `AprobarExpediente`, `AprobarExento`, `ConfirmarPago`, `ExpirarOrden`, `PasarAAutorizacion`, `Firmar`, `Regresar`, `Rechazar`, `Cancelar`, `VencerPlazo`, `Denegar`, `DeOficio`.
  - `Quien` (enum): `Sistema`, `Solicitante`, `Rol(Rol)`.
  - `Tramite` (struct), `CambioEstado` (struct), `NuevoTramite`, `PredioParaTramite`, `Requisito`, `ResumenTramite`, `EventoHistorial`, `DetalleTramite`, `FiltroTramites`.
  - Trait: `RepoTramites`.
  - Constantes: `PLAZO_DIAS_HABILES = 15`.
- **Máquinas de estado y transiciones**:
  - Función `aplicar(estado: EstadoTramite, evento: EventoTramite) -> Resultado<EstadoTramite>`:
    - Exactamente 14 transiciones válidas según ERS §8.1:
      1. `(Recibido, DocumentosCompletos)` -> `EnRevision`
      2. `(Recibido, Cancelar)` -> `Cancelado`
      3. `(Recibido, DeOficio)` -> `PorAutorizar` (exclusivo para CambioZona)
      4. `(EnRevision, Observar)` -> `Observaciones`
      5. `(EnRevision, AprobarExpediente)` -> `PorPagar`
      6. `(EnRevision, AprobarExento)` -> `PorAutorizar`
      7. `(EnRevision, Rechazar)` -> `Rechazado`
      8. `(Observaciones, Corregir)` -> `EnRevision`
      9. `(Observaciones, VencerPlazo)` -> `Vencido`
      10. `(PorPagar, ConfirmarPago)` -> `Pagado`
      11. `(PorPagar, ExpirarOrden)` -> `Vencido`
      12. `(Pagado, PasarAAutorizacion)` -> `PorAutorizar`
      13. `(PorAutorizar, Firmar)` -> `Emitido`
      14. `(PorAutorizar, Regresar)` -> `Observaciones`
      15. `(PorAutorizar, Denegar)` -> `Rechazado`
    - Estados terminales (no admiten eventos): `Emitido`, `Rechazado`, `Vencido`, `Cancelado`.
  - Método `Tramite::transicionar`:
    - Valida autorización de actor según `evento.quien()`:
      - `Sistema`: worker/webhook (`actor = None`).
      - `Solicitante`: ciudadano o notaría que inició el trámite (`actor.usuario_id == self.solicitante_id`).
      - `Rol::Ventanilla`: `Observar`, `AprobarExpediente`, `AprobarExento`, `Rechazar`, `DeOficio`.
      - `Rol::Director`: `Firmar`, `Regresar`, `Denegar`.
    - Eventos con motivo obligatorio (`exige_motivo()`): `Observar`, `Regresar`, `Rechazar`, `Denegar`. Falla con 422 si viene vacío.
    - **Separación de funciones (SoD - ERS §4.2)**:
      - En `Firmar`: Quien autoriza (`firmante`) no puede ser quien atendió el trámite (`atendido_por`) ni el solicitante original (`solicitante_id`).
      - En `AprobarExpediente`, `AprobarExento`, `Observar`: El usuario de ventanilla no puede ser el solicitante del trámite (`usuario_id != self.solicitante_id`).
      - En `DeOficio`: Fija `atendido_por = actor`, asegurando que ese mismo usuario no pueda posteriormente autorizar/firmar.
- **Reglas de negocio**:
  - Días de vigencia del documento emitido: `Cedula` = 90 días; `NoAdeudo` = 60 días; los demás trámites no emiten documento con caducidad (`None`).
  - Solo `Cedula` y `NoAdeudo` pueden solicitarse en línea por ciudadano/notaría; el resto son movimientos iniciados en ventanilla.
  - `sumar_dias_habiles`: Añade $N$ días saltando sábados, domingos y las fechas contenidas en el conjunto `inhabiles`.
- **Pruebas unitarias (`#[test]`)**: **6** (`cambio_de_zona_se_abre_de_oficio_y_lo_firma_otro`, `rf_mov_02_el_director_deniega_con_motivo`, `solo_las_transiciones_de_la_ers`, `camino_feliz_de_cedula`, `quien_puede_y_separacion_de_funciones`, `quince_dias_habiles`).

---

### 2.7. `crates/core/src/documentos.rs`
- **Tipos**:
  - `EstadoDocumento` (enum): `Pendiente`, `Validando`, `AprobadoAutomatico`, `EnRevisionManual`, `AprobadoManual`, `Rechazado`, `Vencido`.
  - `EventoDocumento` (enum): `TomarValidacion`, `ProveedorCoincide`, `EnviarARevision`, `AprobarManual`, `Rechazar { motivo }`, `Vencer`.
  - `CambioDocumento` (struct), `Documento` (struct), `NuevoDocumento` (struct), `DocumentoExpediente` (struct), `Situacion` (struct).
  - Trait: `RepoDocumentos`.
  - Constantes: `MIMES_PERMITIDOS = ["application/pdf", "image/jpeg", "image/png"]`, `BYTES_MAXIMO = 15 * 1024 * 1024` (15 MiB).
- **Máquinas de estado y transiciones**:
  - Función `aplicar(estado: EstadoDocumento, evento: &EventoDocumento, actor: Option<&Actor>) -> Resultado<CambioDocumento>`:
    - Eventos automáticos (`actor = None`):
      - `(Pendiente, TomarValidacion)` -> `Validando`
      - `(Validando, ProveedorCoincide)` -> `AprobadoAutomatico`
      - `(Validando, EnviarARevision)` -> `EnRevisionManual`
      - `(AprobadoAutomatico | AprobadoManual, Vencer)` -> `Vencido`
    - Eventos manuales (`actor` con `Rol::Ventanilla`):
      - `(EnRevisionManual, AprobarManual)` -> `AprobadoManual`
      - `(EnRevisionManual, Rechazar { motivo })` -> `Rechazado` (motivo obligatorio no en blanco)
- **Reglas de negocio**:
  - Validación de contenido real: El tipo MIME no se cree del cliente; se inspeccionan los números mágicos:
    - PDF: Inicia con `b"%PDF-"`.
    - JPEG: Inicia con `&[0xFF, 0xD8, 0xFF]`.
    - PNG: Inicia con `b"\x89PNG\r\n\x1a\n"`.
  - Tamaño estrictamente `> 0` y `<= 15 MiB`.
  - `puede_subir`: Falla si el documento no pertenece a los requisitos del trámite, si ya está aprobado o si ya está en estado entregado/en revisión.
  - `Situacion::dictamen`: Devuelve `Some(true)` (expediente aprobado) si faltan 0 documentos obligatorios, no hay rechazados y quedan 0 pendientes por revisar. Devuelve `Some(false)` si hay rechazados y 0 pendientes de revisión.
- **Pruebas unitarias (`#[test]`)**: **3** (`falla_del_proveedor_va_a_revision_y_rechazo_exige_motivo`, `archivo_por_contenido`, `expediente_de_punta_a_punta`).

---

### 2.8. `crates/core/src/emision.rs`
- **Tipos**:
  - `Construccion` (struct): `tipologia`, `estado`, `terminacion`, `anio`, `area_m2`, `valor_m2: Option<Dinero>`.
  - `Valuacion` (struct): `terreno: Dinero`, `construcciones: Dinero`, `total: Dinero`, `provisional: bool`.
  - `EjercicioPredial` (struct): `ejercicio`, `bimestres`, `importe`, `pagado`, `saldo`.
  - `DatosEmision` (struct), `NuevaEmision` (struct), `DocumentoTramite` (struct).
  - Trait: `RepoEmision`.
- **Máquinas de estado**: No tiene máquina de estados propia (es un proceso de cálculo y emisión disparado desde trámite).
- **Reglas de negocio**:
  - Algoritmo de valuación `valuar`:
    - Terreno: $\text{Superficie} \times \prod(\text{coeficientes}) \times \text{Valor Suelo/m}^2$.
    - Construcción: $\sum (\text{Área}_i \times \text{Valor Tipología}_i)$.
    - Total: Terreno $+$ Construcciones.
    - Condición de provisionalidad: Es `provisional = true` si falta el valor de suelo, si `valor_autorizado == false`, o si alguna de las construcciones carece de valor unitario vigente en catálogo.
  - `DatosEmision::sin_adeudo`: Exige que todos los ejercicios prediales tengan `saldo <= 0` para poder emitir la constancia de no adeudo.
- **Pruebas unitarias (`#[test]`)**: **3** (`rf_tra_06_ejemplo_del_prototipo`, `rf_tra_06_coeficientes_y_redondeo`, `rf_tra_06_sin_valor_autorizado_es_provisional`).

---

### 2.9. `crates/core/src/estadisticas.rs`
- **Tipos**:
  - `TipoZona` (enum): `Urbana`, `Suburbana`, `Rural`.
  - `Servicio` (enum, 9 servicios en orden fijo): `AguaPotable`, `DrenajeSanitario`, `AlumbradoPublico`, `Pavimento`, `EnergiaElectrica`, `BanquetasGuarniciones`, `RecoleccionResiduos`, `TransportePublico`, `InternetTelefonia`.
  - `FiltroServicios`, `Cobertura`, `CoberturaColonia`, `CalleServicios`, `ReporteServicios`.
  - Trait: `RepoEstadisticas`.
  - Constantes: `UMBRAL_CALLE = 5`.
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**:
  - Porcentaje de cobertura: Redondeado a 1 decimal: `(1000.0 * con / predios).round() / 10.0`. Si predios es 0, retorna `0.0`.
  - Ordenación del reporte: Las colonias se ordenan descendentemente por su cobertura promedio (y alfabéticamente por nombre ante empates); las calles se ordenan ascendentemente por cantidad de servicios disponibles (peores primero).
- **Pruebas unitarias (`#[test]`)**: **1** (`rf_est_01_total_porcentajes_y_orden`).

---

### 2.10. `crates/core/src/firmas.rs`
- **Tipos**:
  - `CargaFirmada` (struct): `uuid: Uuid`, `tipo: String`, `folio: String`, `clave: Option<String>`, `sha256: String`, `vigente_hasta: Option<NaiveDate>`, `kid: String`.
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**:
  - Carga canónica (`canonica()`): Serialización en JSON con claves ordenadas lexicográficamente (mediante `serde_json::to_value` sobre `BTreeMap`) y sin espacios en blanco (`serde_json::to_vec`).
  - Ed25519: Llave privada de 32 bytes (`[u8; 32]`), clave pública derivada de 32 bytes, y firma resultante de 64 bytes (`[u8; 64]`).
  - Verificación pura: `verificar(clave_publica, carga, firma)` valida que la firma de 64 bytes sea matemáticamente válida para los bytes exactos de la carga canónica.
- **Pruebas unitarias (`#[test]`)**: **2** (`canonica_ordena_llaves_y_no_lleva_espacios`, `firma_y_verifica_y_rechaza_alteraciones`).

---

### 2.11. `crates/core/src/ordenes.rs`
- **Tipos**:
  - `EstadoOt` (enum): `Abierta => "abierta"`, `EnTrazo => "en_trazo"`, `PorAutorizar => "por_autorizar"`, `Cerrada => "cerrada"`, `Cancelada => "cancelada"`.
  - `EventoOt` (enum): `Trazar`, `Descartar`, `EnviarAAutorizacion`, `Regresar { motivo }`, `Autorizar`, `Cancelar { motivo }`.
  - `OrdenTrabajo` (struct): `id`, `tramite_id`, `estado`, `abierta_por`, `editor_id`, `autorizada_por`, `observaciones`.
  - `ValidacionTrazo`, `ResumenOt`, `RolOt` (`Origen`, `Resultado`), `Anillo` (`Vec<[f64; 2]>`), `PredioOt`, `DetalleOt`, `CambioZona`, `PredioZona`, `ValidacionOt`, `UbicacionClave`.
  - Trait: `RepoOrdenes`.
- **Máquinas de estado y transiciones**:
  - Método `OrdenTrabajo::aplicar(&mut self, evento: &EventoOt, actor: &Actor, hay_borrador: bool) -> Resultado<()>`:
    - Permisos de rol:
      - `Trazar`, `Descartar`, `EnviarAAutorizacion`: Rol exclusivo `Rol::Editor`. Si la OT ya tiene asignado otro editor (`editor_id`), se prohíbe el acceso a un editor distinto.
      - `Regresar`, `Autorizar`, `Cancelar`: Rol exclusivo `Rol::Director`.
    - Transiciones:
      - `(Abierta | EnTrazo, Trazar)` -> `EnTrazo` (asigna `editor_id = Some(actor.usuario_id)`).
      - `(EnTrazo, Descartar)` -> `Abierta`.
      - `(EnTrazo, EnviarAAutorizacion)` -> `PorAutorizar` (requiere `hay_borrador == true`; si no hay trazo, devuelve error 409).
      - `(PorAutorizar, Regresar { motivo })` -> `EnTrazo` (motivo obligatorio no vacío, guarda en `observaciones`).
      - `(PorAutorizar, Cancelar { motivo })` -> `Cancelada` (motivo obligatorio no vacío).
      - `(PorAutorizar, Autorizar)` -> `Cerrada`.
    - **Separación de funciones (SoD)**: En `Autorizar`, el Director no puede ser quien trazó (`actor.usuario_id != self.editor_id`) ni quien abrió la orden (`actor.usuario_id != self.abierta_por`). Falla con `ErrorDominio::SeparacionFunciones`.
- **Reglas de negocio**:
  - `ValidacionTrazo::es_valido`: Polígono cerrado válido (sin auto-intersección), ubicado dentro de los límites municipales de Coatzacoalcos, dentro de una manzana censal y sin traslape geométrico con predios activos existentes.
  - `evaluar`: En subdivisión, exige al menos 2 lotes y que la suma de sus superficies cuadre con el predio madre (tolerancia de 1 m² o 0.5% del área madre). En alta y fusión, exige exactamente 1 polígono.
- **Pruebas unitarias (`#[test]`)**: **5** (`rf_edi_camino_feliz_y_regreso`, `rf_edi_04_separacion_de_funciones`, `rf_edi_03_problema_del_trazo`, `rf_mov_04_la_subdivision_cuadra_con_la_madre`, `rf_mov_03_alta_y_fusion_son_un_poligono`).

---

### 2.12. `crates/core/src/pagos.rs`
- **Tipos**:
  - `EstadoOrdenPago` (enum): `Pendiente => "pendiente"`, `Pagada => "pagada"`, `Expirada => "expirada"`, `Cancelada => "cancelada"`.
  - `EstadoCargo` (enum): `InProgress => "in_progress"`, `ChargePending => "charge_pending"`, `Completed => "completed"`, `Failed => "failed"`, `Cancelled => "cancelled"`, `Refunded => "refunded"`.
  - `MetodoPago` (enum): `Tarjeta => "card"`, `Spei => "bank_account"`, `Tienda => "store"`.
  - `EventoOrden` (enum): `CargoCompletado`, `Expirar`, `Cancelar { justificacion }`.
  - `OrdenPago`, `MetodoCargo`, `SolicitudCargo`, `ClienteCargo`, `CargoPasarela`, `Concepto`, `CargoResumen`, `PagoRegistrado`, `EventoWebhook`, `Discrepancia`, `CorridaConciliacion`, `DatosRecibo`, `NuevoRecibo`, `ReciboEmitido`.
  - Traits: `RepoPagos`, `RepoConciliacionDiaria`, `RepoRecibos`, `RepoConciliacion`.
- **Máquinas de estado y transiciones**:
  - `EstadoCargo::puede_pasar_a(self, nuevo)`: Solo permite avance hacia adelante:
    - `ChargePending` -> `Completed` o `Failed`
    - `InProgress` -> `Completed`, `Failed` o `Cancelled`
    - `Completed` -> `Refunded`
  - `OrdenPago::aplicar(&mut self, evento: &EventoOrden, actor: Option<&Actor>) -> Resultado<()>`:
    - `(Pendiente, CargoCompletado, None)` -> `Pagada` (disparado solo por el sistema tras confirmar cargo en Openpay).
    - `(Pendiente, Expirar, None)` -> `Expirada` (disparado por conciliación/vencimiento).
    - `(Pendiente, Cancelar { justificacion }, Some(actor))` -> `Cancelada` (solo permitido para `Rol::Cajero`, justificación obligatoria no vacía).
    - Cualquier otro caso -> `TransicionInvalida` o `Prohibido`.
- **Reglas de negocio**:
  - `monto_orden`: Los conceptos no pueden estar vacíos; todas las tarifas deben estar en `"MXN"` (tarifas en UMA aún no se cobran en línea); el total debe ser estrictamente mayor a 0.
  - `order_id_intento`: Formato `{orden.order_id}-{intentos + 1}` para evitar colisiones en Openpay al reintentar pagos.
  - `OrdenPago::cubre`: Un cargo cubre una orden solo si `cargo.estado == Completed` y `cargo.monto == self.monto` exacto (comparación a centavos enteros).
  - Formas de pago SAT (`MetodoPago::forma_pago_sat`): Tarjeta -> `"04/28 · Tarjeta bancaria"`; Spei -> `"03 · Transferencia electrónica de fondos (SPEI)"`; Tienda -> `"01 · Efectivo en tienda (Paynet)"`.
- **Pruebas unitarias (`#[test]`)**: **3** (`orden_y_cancelacion`, `cargo_solo_avanza_y_monto_exacto`, `monto_de_la_orden`).

---

### 2.13. `crates/core/src/propiedad.rs`
- **Tipos**:
  - `AFavor` (enum): `Comprador => "comprador"`, `Propietario => "propietario"`.
  - `Opuesta` (struct): `por`, `motivo`, `en: DateTime<Utc>`.
  - `Oposicion` (struct): `plazo: NaiveDate`, `plazo_vencido: bool`, `opuesta: Option<Opuesta>`, `a_favor: Option<AFavor>`, `motivo_resolucion: Option<String>`.
  - `OposicionPendiente`, `PredioCompra`.
  - Trait: `RepoPropiedad`.
  - Constantes: `PLAZO_OPOSICION_DIAS_HABILES = 5`.
- **Máquinas de estado y transiciones**:
  - `Oposicion::permite_autorizar(&self) -> Resultado<()>`:
    - Si `a_favor == Some(AFavor::Comprador)` -> `Ok(())`.
    - Si `a_favor == Some(AFavor::Propietario)` -> Error 409 conflicto (`"La controversia se resolvió a favor del propietario"`).
    - Si `opuesta.is_some()` y `a_favor.is_none()` -> Error 409 conflicto (`"El propietario se opuso: resuelve la controversia antes de autorizar"`).
    - Si no hay oposición y `!plazo_vencido` -> Error 409 conflicto (`"El propietario puede oponerse hasta el DD/MM/AAAA; autoriza después"`).
    - Si no hay oposición y `plazo_vencido` -> `Ok(())`.
  - `Oposicion::resolver(&mut self, a_favor: AFavor, motivo: &str)`:
    - Exige que exista una oposición no resuelta (`opuesta.is_some() && a_favor.is_none()`).
    - Motivo de resolución obligatorio.
- **Reglas de negocio**: El comprador no puede consultar los datos del predio ajeno antes de solicitar el trámite (protegido por RLS); la búsqueda preliminar se realiza con validación de existencia por clave.
- **Pruebas unitarias (`#[test]`)**: **2** (`rf_mov_02_autorizar_espera_el_plazo_y_la_controversia`, `rf_mov_02_solo_se_resuelve_una_oposicion_presentada`).

---

### 2.14. `crates/core/src/recibos.rs`
- **Tipos**:
  - `ContratoId`, `ReciboServicioId`, `LoteId` (vía `id!`).
  - `TipoServicio` (enum): `Luz => "luz"`, `Agua => "agua"`, `Predial => "predial"`.
  - `OrigenRecibo` (enum): `ConvenioArchivo`, `CargaCiudadano`, `CapturaVentanilla`, `ProveedorSimulado`, `PadronPredial`.
  - `EstadoRecibo` (enum): `Pendiente => "pendiente"`, `Pagado => "pagado"`, `Vencido => "vencido"`, `EnAclaracion => "en_aclaracion"`.
  - `Proveedor`, `Contrato`, `Recibo`, `DatosRecibo`, `NuevoRecibo`, `FilaConvenio`, `Rechazo`.
  - Trait: `RepoRecibosServicio`.
  - Constantes: `COLUMNAS_CONVENIO = "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en"`.
- **Máquinas de estado y transiciones**:
  - `EstadoRecibo::efectivo(self, fecha_limite, hoy)`: Si está en `Pendiente` pero `fecha_limite < hoy`, se evalúa y muestra como `Vencido`.
- **Reglas de negocio**:
  - `DatosRecibo::validar`:
    - `periodo_fin > periodo_inicio` estricto.
    - `fecha_limite >= fecha_emision`.
    - `consumo >= 0` si existe.
    - Si `estado == Pagado`, `pagado_en` es estrictamente obligatorio. Si `estado != Pagado`, `pagado_en` debe ser `None`.
  - `leer_convenio`:
    - Valida que la primera fila coincida con el encabezado exacto `COLUMNAS_CONVENIO` (soporta UTF-8 BOM `\u{feff}`).
    - Procesa línea a línea: filas con errores de parseo se aíslan en la lista `rechazos` (con número de línea y mensaje de error) sin abortar el procesamiento del resto del lote.
    - En el archivo, `periodo_fin` representa el último día facturado; al cargarse en dominio se le suma 1 día (`+ Days::new(1)`) para mantener la convención interna de rangos semiabiertos `[inicio, fin)`.
- **Pruebas unitarias (`#[test]`)**: **3** (`rf_42_lee_el_convenio_y_rechaza_por_fila`, `rf_42_encabezado_distinto_rechaza_el_archivo`, `rf_40_pendiente_vencido_se_muestra_vencido`).

---

### 2.15. `crates/core/src/trabajos.rs`
- **Tipos**:
  - `EstadoTrabajo` (enum derivado): `Pendiente => "pendiente"`, `EnCurso => "en_curso"`, `Fallido => "fallido"`, `Terminado => "terminado"`, `Descartado => "descartado"`.
  - `AccionTrabajo` (enum): `Reintentar`, `Descartar { motivo }`.
  - `ResumenTrabajo` (struct), `FiltroTrabajos` (struct).
  - Trait: `RepoTrabajos`.
- **Máquinas de estado y transiciones**:
  - `EstadoTrabajo::validar(self, accion: &AccionTrabajo) -> Resultado<()>`:
    - **Solo** un trabajo en estado `Fallido` (dead letter) puede manipularse manualmente. Si está en `Pendiente`, `EnCurso`, `Terminado` o `Descartado`, la acción es rechazada con `TransicionInvalida`.
    - Si la acción es `Descartar`, el `motivo` es estrictamente obligatorio.
- **Reglas de negocio**: Los trabajos nunca exponen su payload en resúmenes o APIs públicas para proteger datos personales (correos, nombres, importes).
- **Pruebas unitarias (`#[test]`)**: **2** (`solo_un_fallido_se_reintenta_o_descarta`, `descartar_exige_motivo`).

---

### 2.16. `crates/core/src/catalogos.rs`
- **Tipos**:
  - `DiaInhabil` (struct): `fecha: NaiveDate`, `motivo: String`.
  - `AplicaA` (enum): `Ambas => "ambas"`, `Fisica => "fisica"`, `Moral => "moral"`.
  - `Validador` (enum): `Ine => "ine"`, `Predial => "predial"`.
  - `TipoDocumento` (struct), `Requisito` (struct).
  - Trait: `RepoCatalogos`.
- **Máquinas de estado**: Ninguna.
- **Reglas de negocio**:
  - `DiaInhabil::nuevo`: `fecha > hoy` (solo días a partir de mañana). Motivo entre 3 y 120 caracteres.
  - `puede_quitar_dia`: `fecha > hoy` (los días inhábiles pasados o de hoy ya afectaron plazos legales y no se pueden eliminar).
  - `TipoDocumento::nuevo`: `clave` de 2 a 30 caracteres alfanuméricos en mayúsculas iniciando con letra (`^[A-Z][A-Z0-9_]*$`). `vigencia_dias` opcional pero acotado entre 1 y 3650 días.
- **Pruebas unitarias (`#[test]`)**: **2** (`dias_inhabiles_solo_a_futuro`, `tipo_documento_y_requisito`).

---

### 2.17. `crates/core/src/administracion.rs`
- **Tipos**:
  - `Paginacion` (struct), `Pagina<T>` (struct), `EstadoCuenta` (enum: `Activo`, `Bloqueado`, `SinVerificar`, `Baja`), `FiltroUsuarios`, `UsuarioResumen`, `UsuarioDetalle`, `Objetivo`, `Motivo`, `PermisoDescrito`, `RolConPermisos`, `NuevoRol`, `FiltroBitacora`, `EventoBitacora`, `Cambio`, `RangoEstado`, `FiltroSolicitudes`, `Solicitud`, `VerificacionBitacora`, `UnidadCobro` (`MXN`, `UMA`), `Tarifa`, `NuevaTarifa`, `Catalogo` (8 catálogos), `TablaCatalogo`, `ConteoRolEstado`, `ConteoDia`, `ResumenSolicitudes`, `ConteoEntidad`.
  - Traits: `RepoAdministracion`, `RepoBitacora`, `RepoTarifas`, `RepoPanel`.
- **Máquinas de estado y transiciones**:
  - `validar_cambio_rol(actor, objetivo, clave, base)`: Falla si `actor.usuario_id == objetivo.id` (nadie se cambia su propio rol); falla si el usuario está en `Baja`; falla si ya tiene ese rol asignado; exige que el usuario tenga notaría asignada si `base == Rol::Notaria`.
  - `validar_bloqueo(actor, objetivo)`: Falla si `actor == objetivo`; falla si está en `Baja` o si ya está en `Bloqueada`.
  - `validar_desbloqueo(objetivo, ahora)`: Exige que el usuario esté en `Bloqueada` o que tenga bloqueo temporal activo (`bloqueado_hasta > ahora`).
  - `validar_reinicio_totp(objetivo)`: Exige que el usuario tenga TOTP activo (`tiene_totp == true`).
  - `validar_baja_rol(r)`: No se pueden eliminar los 8 roles de sistema (`r.sistema() == true`), ni roles que tengan al menos 1 usuario asignado (`usuarios > 0`).
  - `cambio_permisos`: Regla estricta de separación de funciones: Un rol con base `Administrador` no puede recibir permisos de los módulos `tramite:`, `cedula:` ni `movimiento:`. Además, el rol de Administrador de sistema no puede perder su permiso base `usuario:administrar:todos`.
- **Reglas de negocio**:
  - Bitácora (`resumir_cambios`): Oculta con la máscara `"[protegido]"` cualquier campo sensible (`hash`, `secret`, `token`, `totp`, `contrasena`, `password`, `llave_privada`).
  - Tarifas (`NuevaTarifa::nueva`): No retroactivas (`desde >= hoy`). En `version_a_cerrar`, solo se permite cerrar una versión abierta previa que haya iniciado estrictamente antes de `desde`.
- **Pruebas unitarias (`#[test]`)**: **12** (`cambio_de_permisos_respeta_separacion_de_funciones`, `paginacion_con_limites`, `rf_adm_01_no_a_si_mismo`, `rf_adm_01_roles_creados`, `rol_igual_o_notaria_sin_notaria`, `desbloqueo_y_totp`, `motivo_recortado`, `rf_adm_02_cambios_sin_secretos`, `insert_lista_todos_los_campos`, `rango_de_estado_http`, `rf_adm_01_version_de_tarifa`, `catalogo_en_orden_y_sin_secretos`).

---

### 2.18. `crates/core/src/valores/mod.rs`
- **Tipos**: `ErrorValor(pub &'static str)`. Función `fecha_aammdd(texto: &str, siglo: i32) -> Option<chrono::NaiveDate>`.
- **Pruebas unitarias (`#[test]`)**: **0**.

---

### 2.19. `crates/core/src/valores/clave_catastral.rs`
- **Tipos**: `ClaveCatastral(String)`, `PartesClave`.
- **Reglas de negocio**:
  - 22 dígitos ASCII numéricos.
  - Anchos de componentes: Zona (2), Municipio (3, '040'), Localidad (4), Región (2), Manzana (3), Lote (3), Nivel (2), Departamento (2), Dígito verificador (1).
  - Dígito verificador: Algoritmo de Luhn (módulo 10) sobre los primeros 21 dígitos:
    $$\text{peso}_i = (i \pmod 2 == 0) \ ? \ 2 : 1 \quad \text{(recorriendo de derecha a izquierda)}$$
    $$\text{si } (d \times \text{peso}) > 9 \implies (d \times \text{peso}) - 9$$
    $$\text{DV} = (10 - (\text{suma} \pmod{10})) \pmod{10}$$
- **Pruebas unitarias (`#[test]`)**: **2** (`componer_y_validar_ida_y_vuelta`, `rechaza_digito_y_formato`).

---

### 2.20. `crates/core/src/valores/contacto.rs`
- **Tipos**: `Correo(String)`, `Celular(String)`.
- **Reglas de negocio**:
  - `Correo`: Normalizado a minúsculas, longitud $\le 254$ caracteres, local $\le 64$, sin espacios, sin puntos al inicio/fin/consecutivos en dominio.
  - `Celular`: Extrae dígitos numéricos; si tiene 10 dígitos o 12 iniciando en `52`, normaliza a formato canónico `+52{10_digitos}`.
- **Pruebas unitarias (`#[test]`)**: **2** (`correo`, `celular_normaliza_a_mas_52`).

---

### 2.21. `crates/core/src/valores/contrasena.rs`
- **Tipos**: `Contrasena(String)`.
- **Reglas de negocio**:
  - Longitud mínima de 12 caracteres y máxima de 128 caracteres.
  - No implementa `Display`, `Serialize` ni `Clone`. Su `Debug` imprime siempre `Contrasena(***)`. El valor en texto claro solo se expone mediante `.exponer()` para el puerto de hash.
- **Pruebas unitarias (`#[test]`)**: **1** (`longitud_y_debug_oculto`).

---

### 2.22. `crates/core/src/valores/curp.rs`
- **Tipos**: `Curp(String)`, `Sexo` (`Hombre`, `Mujer`, `NoBinario`).
- **Reglas de negocio**:
  - 18 caracteres en mayúsculas: 4 letras iniciales (la 2da es vocal/X) + 6 dígitos fecha (AAMMDD) + sexo (`H`, `M`, `X`) + 2 letras de entidad federativa (de 33 válidas, incluyendo `"NE"`) + 3 consonantes internas + 1 carácter diferenciador de siglo (dígito numérico -> siglo XX / 1900; letra -> siglo XXI / 2000) + 1 dígito verificador numérico.
  - Dígito verificador: Diccionario `"0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ"`.
    $$\text{suma} = \sum_{i=0}^{16} \text{posicion}(c_i) \times (18 - i)$$
    $$\text{DV} = (10 - (\text{suma} \pmod{10})) \pmod{10}$$
- **Pruebas unitarias (`#[test]`)**: **3** (`acepta_curps_reales`, `rechaza_lo_que_no_es_curp`, `completar_calcula_el_digito`).

---

### 2.23. `crates/core/src/valores/dinero.rs`
- **Tipos**: `Dinero(Decimal)` (envolviendo `rust_decimal::Decimal`), `ErrorDinero`.
- **Reglas de negocio**:
  - Invariantes: Nunca negativo y a lo más dos decimales (`rescale(2)`).
  - Serialización JSON: **Serializa como STRING con dos decimales** (`"200.00"`, `"0.00"`). Jamás como flotante `f64`.
  - Redondeo: `MidpointAwayFromZero` (redondeo bancario/tesorería medio hacia arriba).
  - `con_letra()`: Genera el texto formal en español mexicano en mayúsculas (ej. `"NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N."`, `"UN MILLÓN DE PESOS 00/100 M.N."`).
  - `Display`: Formato monetario mexicano `"$1,234.50"`.
- **Pruebas unitarias (`#[test]`)**: **7** (`importe_con_letra`, `rechaza_negativos_y_fracciones_de_centavo`, `suma_exacta_donde_f64_falla`, `multiplicar_redondea_medio_hacia_arriba`, `centavos_ida_y_vuelta`, `formato_es_mx`, `json_como_texto_y_valida_al_deserializar`).

---

### 2.24. `crates/core/src/valores/rfc.rs`
- **Tipos**: `Rfc(String)`.
- **Reglas de negocio**:
  - Persona física: 13 caracteres (4 letras + 6 dígitos fecha + 3 homoclave).
  - Persona moral: 12 caracteres (3 letras + 6 dígitos fecha + 3 homoclave).
  - Caracteres alfabéticos admiten `A-Z`, `&` y `Ñ`. La fecha debe ser válida en el siglo 1900 o 2000.
- **Pruebas unitarias (`#[test]`)**: **2** (`fisica_y_moral`, `rechaza_formato_y_fecha`).

---

### Resumen de Pruebas Unitarias en `crates/core`
| Módulo | Pruebas Unitarias (`#[test]`) |
| :--- | :---: |
| `macros.rs` | 0 |
| `compartido.rs` | 3 |
| `puertos.rs` | 0 |
| `cuentas.rs` | 3 |
| `predios.rs` | 3 |
| `tramites.rs` | 6 |
| `documentos.rs` | 3 |
| `emision.rs` | 3 |
| `estadisticas.rs` | 1 |
| `firmas.rs` | 2 |
| `ordenes.rs` | 5 |
| `pagos.rs` | 3 |
| `propiedad.rs` | 2 |
| `recibos.rs` | 3 |
| `trabajos.rs` | 2 |
| `catalogos.rs` | 2 |
| `administracion.rs` | 12 |
| `valores/mod.rs` | 0 |
| `valores/clave_catastral.rs` | 2 |
| `valores/contacto.rs` | 2 |
| `valores/contrasena.rs` | 1 |
| `valores/curp.rs` | 3 |
| `valores/dinero.rs` | 7 |
| `valores/rfc.rs` | 2 |
| **TOTAL `catastro-core`** | **65 pruebas unitarias** |

---

# 3. Infraestructura de `crates/api/src`

### 3.1. Rol de cada pieza de infraestructura
- **`main.rs`**: Punto de entrada binario.
  - Parsea subcomandos de CLI: `openapi` (imprime JSON de OpenAPI), `migrar` (corre migraciones SQLx con el pool de dueño), `demo` (siembra usuarios demo si `PERMITIR_DEMO=1`), `llave` (crea llave Ed25519 y registra clave pública).
  - Inicia tracing, lee configuración (`Config::desde_entorno()`), inicializa `Totp`, conecta los dos pools (`pool` de app y `pool_publico` de consulta QR), inicializa el canal y tarea de `ObservadorBd`, inicializa el worker de fondo en una tarea Tokio (`Worker::correr()`), monta el router HTTP y lo sirve en `TcpListener` con apagado controlado (*graceful shutdown*).
- **`app.rs`**: Ensambla el árbol de rutas HTTP (`/api/v1`), Swagger UI (`/api/v1/docs`), exportación de especificación OpenAPI (`utoipa`), y la cadena de capas y middlewares Tower/Axum.
- **`sesion.rs`**: Extractor de sesión `Sesion` vía `FromRequestParts`:
  - Lee la cookie `catastro_sesion` (UUID v7).
  - Ejecuta una transacción de base de datos corta para buscar la sesión, verificar vigencia (`ahora < expira && ahora - ultimo_uso < 30 min`), refrescar `ultimo_uso` (`tocar`), cargar permisos y armar el `Contexto` con `Actor`.
  - Proporciona validación de permisos mediante `exigir("recurso:accion:alcance")` y control de MFA para personal del Ayuntamiento.
  - Proporciona extractor anónimo `RequestId` para endpoints públicos.
- **`error.rs`**: Mapeador central de errores a respuestas RFC 9457 `application/problem+json`. Traduce errores de dominio (`ErrorDominio`), base de datos (`sqlx::Error`) y fallas técnicas a respuestas estructuradas con el objeto `Problema`.
- **`idempotencia.rs`**: Middleware de idempotencia mediante la función de envoltorio `una_vez`:
  - Exige encabezado `Idempotency-Key`.
  - Reserva la clave por usuario en `seguridad.idempotencia`.
  - Calcula la huella SHA-256 (`alcance + b"\0" + cuerpo`).
  - Almacena la respuesta HTTP serializada y, en reintentos idénticos, la retorna sin re-ejecutar. Borra la reserva si el handler falla.
- **`auditoria/mod.rs` y `auditoria/observadores.rs`**:
  - Implementa el patrón *Observer*: `Auditor` como sujeto y `Observador` como suscriptor.
  - Middleware `auditar`: intercepta cada petición HTTP (salvo las rutas `/salud`), calcula duración, método, ruta parametrizada (`MatchedPath`), código de estado, IP y User-Agent, e informa a los observadores.
  - `ObservadorTracing`: emite log estructurado.
  - `ObservadorBd`: encola el evento en un canal MPSC de memoria (`CAPACIDAD = 10_000`) sin bloquear el hilo HTTP. Una tarea en segundo plano procesa lotes de hasta 500 registros y los inserta masivamente en `auditoria.registro_solicitud` usando `UNNEST`.
- **`trabajos.rs`**: Worker del outbox en segundo plano (`Worker`):
  - Bucle continuo que consulta `auditoria.cola_trabajo` usando `SELECT ... FOR UPDATE SKIP LOCKED` con expiración de candado de 5 minutos.
  - Ejecuta trabajos externos: `EnviarCorreo` (vía Resend), `ConsultarCargo` (vía Openpay), `Conciliar` (diaria), `EmitirDocumento` (generación y firma de Cédula/Constancia PDF), `EmitirRecibo` (generación y firma de Recibo oficial PDF), `AvisarTramite` (notificación por correo).
  - Manejo de fallos: reintento con backoff exponencial ($2^{\text{intentos}}$ minutos); al alcanzar `max_intentos` queda como *dead letter* (`fallido`).
- **`correos.rs`**: Generador de plantillas HTML y texto plano institucionales:
  - Estilos en línea, colores guinda (`#9B2247`, `#611232`) y dorado (`#A57F2C`).
  - Embebe logotipo mediante `cid:logo` (adjunto inline).
  - Funciones especializadas: `verificacion`, `recuperacion`, `invitacion`, `aviso_tramite`.
  - Leyenda institucional obligatoria: `"PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL"`.
- **`infra/`**:
  - `archivos.rs`: Envoltorio unificado de almacenamiento (Cloudflare R2 si hay credenciales; si no, `HashMap` en memoria protegido con `Mutex`).
  - `argon.rs`: Implementación de `HashContrasenas` mediante Argon2id en tareas `spawn_blocking`.
  - `firma.rs`: Implementación de `Firmador` mediante clave privada Ed25519 leída de disco (`LlaveLocal`).
  - `openpay.rs`: Cliente HTTP para Openpay sandbox con Basic Auth (`llave_privada:`) y doble en memoria `PasarelaFalsa`.
  - `pdf.rs`: Generación de PDFs con Typst embebido (`TypstEngine`).
  - `postgres/`: Implementación de la unidad de trabajo `Almacen` (`Pg` y `PgSistema`), transacciones `PgTx` con `set_config` para RLS y repositorios SQLx.
  - `r2.rs`: Cliente S3 para Cloudflare R2 con firmas SigV4 (`rusty-s3`).
  - `resend.rs`: Adaptador HTTP para API de correos Resend con Bearer token.
  - `totp.rs`: Cifrado AES-256-GCM y verificación TOTP (RFC 6238).
- **`config.rs`**: Lectura y validación de variables de entorno para el arranque del servidor.

---

### 3.2. Orden exacto de Middlewares / Layers (`crates/api/src/app.rs`)
En Tower/Axum, las capas añadidas con `.layer()` envuelven a las anteriores; por lo tanto, **la última capa agregada es la primera que recibe la solicitud entrante**.

El orden exacto de ejecución sobre una solicitud HTTP entrante es:

1. **`SetRequestIdLayer::new(X_REQUEST_ID, IdV7)`** (Línea 137):
   - Primera en ejecutarse. Extrae o genera un `x-request-id` en formato UUID v7 y lo fija en las extensiones de la petición.
2. **`TraceLayer::new_for_http()`** (Línea 136):
   - Abre el span de instrumentación de tracing HTTP con el contexto de la solicitud.
3. **`TimeoutLayer::with_status_code(StatusCode::REQUEST_TIMEOUT, 30s)`** (Línea 131-134):
   - Fija un tiempo límite estricto de 30 segundos por solicitud; si expira, responde con código 408 Request Timeout.
4. **`axum::extract::DefaultBodyLimit::disable()`** (Línea 130):
   - Desactiva el límite por defecto de 2 MiB de Axum para dar paso al límite configurable.
5. **`RequestBodyLimitLayer::new(16 * 1024 * 1024)`** (Línea 129):
   - Aplica un límite de carga útil de 16 MiB (15 MiB de archivo + 1 MiB de sobrecarga de multipart).
6. **`CorsLayer`** (Línea 127):
   - Gestiona CORS: orígenes permitidos (`API_ORIGENES_CORS`), credenciales habilitadas (`allow_credentials=true`), métodos `GET, POST, PUT, PATCH, DELETE`, cabeceras `content-type, x-request-id, idempotency-key`, y expone `x-request-id`.
7. **`PropagateRequestIdLayer::new(X_REQUEST_ID)`** (Línea 126):
   - Asegura que la cabecera `x-request-id` se inyecte en la respuesta HTTP saliente hacia el cliente.
8. **`con_auditoria / route_layer(from_fn_with_state(auditor, auditar))`** (Línea 104, 109):
   - Capa aplicada a nivel de ruta coincidente (`route_layer`). Solo ejecuta si la ruta existe (evita registrar 404s no coincidentes) y si no es `/salud`. Mide tiempo de respuesta y despacha el evento al `Auditor`.
9. **Extractores por Handler**:
   - `Sesion`: Valida cookie `catastro_sesion` contra la BD en una transacción corta.
   - `ClaveIdempotencia`: Valida cabecera `idempotency-key` y ejecuta `una_vez`.

---

### 3.3. Variables de entorno leídas por `config.rs` (y complementarias)

| Variable | Tipo / Default | Obligatoria | Uso y Descripción |
| :--- | :--- | :---: | :--- |
| **`API_DIRECCION`** | `SocketAddr` / `"0.0.0.0:8080"` | No | Dirección IP y puerto TCP en los que escucha la API Axum. |
| **`API_ORIGENES_CORS`** | `String` / `""` | No | Lista separada por comas de orígenes permitidos para el middleware de CORS. |
| **`DATABASE_URL`** | `String` / Sin default | **Sí** | Cadena de conexión PostgreSQL para el usuario de aplicación (`catastro_app`), sujeto a RLS. |
| **`DATABASE_URL_PUBLICO`** | `String` / Sin default | **Sí** | Cadena de conexión PostgreSQL con rol `catastro_publico` (solo lectura de vistas públicas para QR). |
| **`URL_PUBLICA`** | `String` / `"http://localhost:5173"` | No | URL base pública de la aplicación web; usada para generar enlaces en correos y URLs de QR. |
| **`RESEND_API_KEY`** | `Option<String>` / `None` | No | Token de API de Resend para envío real de correos. Si falta o está vacía, activa `CorreoFalso`. |
| **`CORREO_REMITENTE`** | `String` / `"Catastro Coatzacoalcos <no-responder@catastro.example>"` | No | Dirección `From` que se adjunta en todos los correos electrónicos enviados. |
| **`OPENPAY_WEBHOOK_USER`** | `String` / `""` | No | Usuario esperado en la cabecera `Authorization: Basic` del webhook de Openpay. |
| **`OPENPAY_WEBHOOK_PASSWORD`**| `String` / `""` | No | Contraseña esperada en la cabecera Basic del webhook. Si falta, el webhook responde 401 a todo. |

#### Variables adicionales leídas en `main.rs` e `infra/*`:
- **`TOTP_LLAVE`** (`main.rs:58` e `infra/totp.rs`): Cadena hexadecimal de 64 caracteres (32 bytes) para cifrar/descifrar secretos TOTP con AES-256-GCM.
- **`FIRMA_LLAVE_PRIVADA_PATH`** (`main.rs:44` e `infra/firma.rs`): Ruta en el sistema de archivos a la llave privada Ed25519 en formato hexadecimal (32 bytes).
- **`FIRMA_KID`** (`main.rs:45` e `infra/firma.rs`): Identificador de la llave de firma vigente (ej. `"dev-2026-01"`).
- **`FIRMA_TITULAR`** (`main.rs:46`): Correo del titular al registrar la llave pública en BD (default `"dir@demo.catastro.example"`).
- **`DATABASE_URL_MIGRACIONES`** (`main.rs:43, 173`): Conexión como dueño de la base de datos para correr migraciones SQLx y registrar llaves.
- **`PERMITIR_DEMO`** (`main.rs:35`): Debe ser `"1"` para permitir la ejecución de `catastro-api demo`.
- **`OPENPAY_BASE_URL`** (`infra/openpay.rs`): Debe ser `https://sandbox-api.openpay.mx` (falla si es producción u otro host).
- **`OPENPAY_MERCHANT_ID`** (`infra/openpay.rs`): Identificador del comercio en Openpay sandbox.
- **`OPENPAY_PRIVATE_KEY`** (`infra/openpay.rs`): Clave privada de Openpay sandbox.
- **`R2_ACCOUNT_ID`**, **`R2_ACCESS_KEY_ID`**, **`R2_SECRET_ACCESS_KEY`**, **`R2_BUCKET`** (`infra/r2.rs`): Credenciales S3 para Cloudflare R2. Si faltan, el almacenamiento conmuta a memoria volátil.

---

# 4. Trampas de Compatibilidad Byte a Byte

Esta sección es crítica para la reescritura en .NET 10: cualquier discrepancia en un solo byte invalidará firmas Ed25519 existentes, tokens TOTP, hashes de contraseñas o cookies de sesión.

---

### 4.1. Formato del JSON canónico que se firma con Ed25519
- **Citas exactas**:
  - `crates/core/src/firmas.rs:15-36` (definición de `CargaFirmada` y método `canonica`).
  - `crates/api/src/infra/firma.rs:14-50` (adaptador `LlaveLocal` e implementación de `Firmador`).
  - `crates/api/src/dominio/verificador.rs:90-92` (verificación de firma sobre carga).
- **Estructura de la carga**:
  ```rust
  pub struct CargaFirmada {
      pub uuid: Uuid,
      pub tipo: String,
      pub folio: String,
      pub clave: Option<String>,
      pub sha256: String,
      pub vigente_hasta: Option<NaiveDate>,
      pub kid: String,
  }
  ```
- **Orden de llaves**: **Estrictamente alfabético**. `serde_json::to_value` produce un mapa respaldado internamente por un `BTreeMap`, garantizando este orden exacto de propiedades en el JSON:
  1. `"clave"`
  2. `"folio"`
  3. `"kid"`
  4. `"sha256"`
  5. `"tipo"`
  6. `"uuid"`
  7. `"vigente_hasta"`
- **Formato de fechas**: Formato ISO-8601 de fecha `"YYYY-MM-DD"`.
- **Formato de UUID**: Cadena en minúsculas separada por guiones `"00000000-0000-0000-0000-000000000000"` (formato estándar `uuid::Uuid`).
- **Serialización de `Option` nulos**: Los campos opcionales nulos **SE SERIALIZAN EXPLÍCITAMENTE COMO `null`** (no se omiten). Ejemplo exacto de prueba en `firmas.rs:75-76`:
  `{"clave":null,"folio":"REC-2026-0000001","kid":"dev-2026-01","sha256":"...","tipo":"recibo_oficial","uuid":"00000000-0000-0000-0000-000000000000","vigente_hasta":null}`
- **Espaciado**: JSON compacto sin ningún espacio (`{"clave":null,"folio":...}`).
- **Codificación de la firma**:
  - En la base de datos (`tramites.documento_emitido.firma`): Se almacena como **`bytea` binario de 64 bytes exactos**.
  - En el QR y en la URL: **No viaja la firma**. Solo viaja el UUID público en la URL `{url_publica}/v/{uuid}`. El verificador carga el documento de la base de datos y comprueba la firma binaria de 64 bytes contra la clave pública de 32 bytes y la carga canónica reconstruida.
- **Origen de la llave**:
  - La clave privada son 32 bytes en bruto derivados de una cadena hexadecimal de 64 caracteres en el archivo apuntado por `FIRMA_LLAVE_PRIVADA_PATH`.
  - La clave pública se deriva de ella (32 bytes) y se almacena en la tabla `seguridad.llave_firma.clave_publica` como `bytea`.

---

### 4.2. Cifrado del secreto TOTP con AES-GCM
- **Citas exactas**:
  - `crates/api/src/infra/totp.rs:25-78`.
  - `crates/api/src/infra/postgres/cuentas.rs:94-115` (almacenamiento en BD).
- **Layout binario**:
  `[ 12 bytes de Nonce ] ‖ [ Ciphertext ] ‖ [ 16 bytes de Tag Poly1305/GCM ]`
  - Longitud del Nonce: 12 bytes (96 bits), generados aleatoriamente con `OsRng` (`totp.rs:56`).
  - El crate Rust `aes-gcm` concatena el tag de autenticación (16 bytes) al final del ciphertext (`totp.rs:58-62`).
  - Al descifrar, valida `guardado.len() >= 12`, toma los primeros 12 bytes como Nonce y los restantes como `ciphertext + tag` (`totp.rs:67-76`).
- **Codificación**:
  - Se guarda directamente como **`bytea` crudo (binario)** en `seguridad.usuario.totp_secreto_cifrado` (sin base64).
- **Origen de la llave**:
  - Variable de entorno `TOTP_LLAVE` (`totp.rs:25-35`, `main.rs:58`). Debe ser una cadena de 64 caracteres hexadecimales que representa 32 bytes de clave simétrica para `Aes256Gcm`.
- **Parámetros TOTP**:
  - Algoritmo: **SHA-1** (`totp.rs:41, 51`).
  - Dígitos: **6 dígitos** (`totp.rs:41, 51`).
  - Periodo: **30 segundos** (`totp.rs:41, 51`).
  - Ventana de tolerancia: **$\pm 1$ paso** ($\pm 30$ segundos de desfase, `totp.rs:51`).
  - Formato URI de enrolamiento:
    `otpauth://totp/Catastro%20Coatzacoalcos:{correo}?secret={secreto_b32}&issuer=Catastro%20Coatzacoalcos&algorithm=SHA1&digits=6&period=30` (`totp.rs:40-42`).

---

### 4.3. Argon2
- **Citas exactas**:
  - `crates/api/src/infra/argon.rs:21-43`.
  - `db/migrations/0001_schema.sql:377`.
- **Variante**: **Argon2id** (`argon.rs:25, 38`).
- **Parámetros**:
  - Versión: `0x13` (`v=19`).
  - Memoria ($m$): **19 MiB** (`19456 KiB`, `argon2::Params::DEFAULT_M_COST`).
  - Iteraciones / Tiempo ($t$): **2** (`argon2::Params::DEFAULT_T_COST`).
  - Paralelismo ($p$): **1 hilo** (`argon2::Params::DEFAULT_P_COST`).
- **Formato PHC del hash**:
  - Cadena estándar PHC almacenada como `text` en la columna `seguridad.usuario.password_hash`:
    `$argon2id$v=19$m=19456,t=2,p=1$<salt_base64>$<hash_base64>`

---

### 4.4. Token de sesión y cookies
- **Citas exactas**:
  - `crates/api/src/sesion.rs:18, 94-102`.
  - `crates/api/src/dominio/cuentas/mod.rs:85-92, 121-124`.
  - `crates/api/src/infra/postgres/sesiones.rs:13-22`.
  - `db/migrations/0001_schema.sql:385-395`.
- **Generación y almacenamiento del token de sesión**:
  - El token es directamente un **UUID v7** generado por la base de datos mediante `uuidv7()` (o `Uuid::now_v7()` en Rust).
  - Se almacena en la columna `seguridad.sesion.sesion_id` como tipo de datos nativo `uuid`.
  - **No se hashea en base de datos**: la clave primaria es el propio UUID aleatorio.
- **Nombre y atributos de la cookie**:
  - Nombre: **`catastro_sesion`** (`sesion.rs:18`).
  - Valor: UUID en formato canónico de 36 caracteres con guiones.
  - Atributos exactos (`dominio/cuentas/mod.rs:86`):
    `catastro_sesion={uuid}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=43200`
    - Duración máxima: 12 horas (`Max-Age=43200`, `servicio::HORAS_SESION * 3600`).
    - Al cerrar sesión: `catastro_sesion=; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=0`.
- **Tokens de un solo uso** (verificación de correo y recuperación de contraseña):
  - Generación: 32 bytes aleatorios del sistema (`OsRng`) codificados en hexadecimal en minúsculas (cadena de 64 caracteres) (`infra/mod.rs:32-36`).
  - Hasheo en BD: Se calcula el SHA-256 binario de dicha cadena (`[u8; 32]`) y se almacena como `bytea` en `seguridad.token_un_uso.token_hash` (`infra/postgres/cuentas.rs:134-142`). El token en claro jamás toca la base de datos.
- **Protección CSRF**:
  - **No existe token ni middleware CSRF**. La defensa en profundidad se apoya en `SameSite=Strict` en la cookie de sesión y en la obligatoriedad de peticiones `application/json` con cabeceras `idempotency-key` en operaciones mutables.

---

### 4.5. Formato JSON de `Dinero`
- **Citas exactas**:
  - `crates/core/Cargo.toml:10` (`rust_decimal` con feature `"serde-with-str"`).
  - `crates/core/src/valores/dinero.rs:20-22, 47-51, 320-331`.
  - `crates/api/src/infra/openpay.rs:188, 213`.
- **Formato en API JSON / REST**:
  - Debido a la combinación de `#[serde(try_from = "Decimal", into = "Decimal")]` con el feature `serde-with-str` de `rust_decimal`, **`Dinero` se serializa y deserializa como STRING JSON**.
  - Ejemplo: `"969.98"`, `"0.00"`, `"1234567.50"` (con comillas).
  - **Escala**: Siempre exactamente **2 decimales fijos** (`rescale(2)`).
  - Al deserializar, cualquier string con más de 2 decimales (ej. `"1.001"`) o con signo negativo (ej. `"-5.00"`) produce un error 422.
- **Excepción para pasarela Openpay**:
  - Openpay rechaza strings para importes; en `infra/openpay.rs:188, 213`, `Dinero` se envía a Openpay como número JSON sin comillas formateado a 2 decimales: `350.00` vía `RawValue`.

---

### 4.6. Formato exacto de `problem+json` (RFC 9457)
- **Citas exactas**:
  - `crates/api/src/error.rs:63-79, 81-157`.
- **Cabecera HTTP**:
  - `Content-Type: application/problem+json` (`error.rs:153`).
- **Campos del cuerpo**:
  - `"type"` (`&'static str`): Identificador corto y estable para bifurcación del cliente (`error.rs:67-68`):
    - `"validacion-fallida"` (422)
    - `"no-encontrado"` (404)
    - `"no-autenticado"` (401)
    - `"prohibido"` (403)
    - `"conflicto-estado"` (409)
    - `"demasiadas-solicitudes"` (429)
    - `"no-disponible"` (503)
    - `"interno"` (500)
  - `"title"` (`&'static str`): Título general en español (ej. `"Hay datos por corregir"` para 422, `"Inicia sesión para continuar"` para 401).
  - `"status"` (`u16`): Código de estado HTTP en número entero (ej. `422`, `401`).
  - `"detail"` (`Option<String>`): Mensaje específico explicativo. Se omite del JSON si es `null` (`skip_serializing_if = "Option::is_none"`).
  - `"campos"` (`Option<BTreeMap<String, String>>`): Diccionario de errores por campo. **Solo aparece en `validacion-fallida` (422)**. Se omite completamente en otros errores. Mapea `nombre_campo` $\to$ `mensaje_error`.

---

### 4.7. Cálculo y almacenamiento de la clave de idempotencia
- **Citas exactas**:
  - `crates/api/src/idempotencia.rs:23-137`.
  - `db/migrations/0001_schema.sql` (tabla `seguridad.idempotencia`).
- **Cabecera HTTP**: `idempotency-key` (case-insensitive).
- **Validación del valor**: Longitud entre 8 y 128 caracteres, alfabeto `[A-Za-z0-9_-]` (`idempotencia.rs:28-30`).
- **Huella SHA-256 (`huella`)**:
  - Se calcula como:
    $$\text{Huella} = \text{hex}(\text{Sha256}(\text{alcance} \mathbin{\Vert} \text{b}\text{"\textbackslash 0"} \mathbin{\Vert} \text{JSON(cuerpo)}))$$
  - `alcance` identifica método y ruta parametrizada (ej. `"POST /api/v1/mis-tramites/..."`).
- **Ámbito por usuario**:
  - La clave de idempotencia está vinculada estrictamente al usuario: clave primaria `(usuario_id, clave)` en la tabla `seguridad.idempotencia`.
- **Mecánica de ciclo de vida**:
  1. `INSERT INTO seguridad.idempotencia (usuario_id, clave, huella) VALUES (...) ON CONFLICT DO NOTHING`:
     - Si inserta: la reserva queda en curso (`codigo = NULL, respuesta = NULL`).
     - Si choca: lee la fila existente:
       - Si `previa.huella != huella`: devuelve 422 (`"Esa clave ya se usó con otra solicitud"`).
       - Si `previa.codigo` y `previa.respuesta` existen: retorna inmediatamente la respuesta guardada con su código HTTP original sin volver a ejecutar nada.
       - Si siguen nulos: la solicitud original aún se está ejecutando en paralelo, retorna 409 (`"Esa solicitud sigue en proceso; espera un momento"`).
  2. Al terminar la ejecución del handler:
     - Si es exitoso (`Ok`): actualiza la fila con `codigo` y `respuesta` (JSON serializado).
     - Si falla (`Err`): **elimina la fila** (`DELETE FROM seguridad.idempotencia`) para que el cliente pueda reintentar la operación con la misma clave.

---

### 4.8. Formato del contenido del código QR
- **Citas exactas**:
  - `crates/api/src/infra/pdf.rs:64-70, 107, 140, 158-161`.
  - `crates/api/src/dominio/pagos/recibo.rs:91`.
  - `crates/api/src/dominio/tramites/emision.rs:333`.
  - `crates/api/src/infra/totp.rs:40-42`.
- **Documentos emitidos (Cédula catastral, Constancia de no adeudo, Recibo oficial)**:
  - El QR contiene **únicamente la URL absoluta de verificación**:
    `{url_publica}/v/{uuid}`
    - Ejemplo: `http://localhost:5173/v/0195f1c2-7d3e-7a00-8b1c-1234567890ab`.
    - No lleva query parameters ni firmas incrustadas en el QR.
  - En el PDF se genera usando el crate `qrcode` renderizado a SVG (`quiet_zone = false`) y se inyecta como imagen SVG vectorial dentro de Typst bajo la variable `d.qr`.
- **Orden de pago (`orden_pago.typ`)**:
  - Contiene la URL web directa para realizar el pago:
    `{url_publica}/mis-tramites/{folio}/pago`.
- **Enrolamiento TOTP**:
  - Contiene la URI estándar de autenticador:
    `otpauth://totp/Catastro%20Coatzacoalcos:{correo}?secret={secreto_b32}&issuer=Catastro%20Coatzacoalcos&algorithm=SHA1&digits=6&period=30`.

---

# 5. Generación de PDFs con Typst

### 5.1. Crate / Librería usada
- En Rust se utiliza el motor oficial de Typst embebido en memoria como biblioteca mediante:
  - `typst = "0.15"`
  - `typst-as-lib = "0.17"` (envoltorio que implementa `TypstEngine` para compilar plantillas con inputs dinámicos en memoria)
  - `typst-layout = "0.15"`
  - `typst-pdf = "0.15"` (exportador a PDF)
  - `qrcode = { version = "0.14", features = ["svg"] }` (generación de SVG del código QR)
- Para la migración a .NET 10, no se recomienda invocar un CLI de Typst por procesos (`Process.Start`) por razones de concurrencia y seguridad; se debe utilizar un binding nativo (P/Invoke a una biblioteca C/Rust que exponga `typst_compile`) o un motor equivalente certificado.

---

### 5.2. Ubicación de las plantillas `.typ`
Todas las plantillas están ubicadas en el directorio `crates/api/plantillas/` y están embebidas en el binario en tiempo de compilación con `include_str!` e `include_bytes!`:
1. **`comun.typ`** (`crates/api/plantillas/comun.typ`):
   - Biblioteca compartida importada por todas las plantillas. Define el diseño base: tamaño papel US Letter (`us-letter`), márgenes `(x: 65pt, top: 52pt, bottom: 70pt)`, tipografía base `Noto Sans` a 8pt, marcas de agua de fondo `SIN VALIDEZ OFICIAL` rotadas a $-32^\circ$ con opacidad del 5%, paleta de colores (`guinda = rgb("#611232")`, `linea = rgb("#CDCCCC")`, `gris = rgb("#555555")`), encabezado con placa de logotipo, cajas de datos, recuadro de firmas con leyenda Ed25519 y pie de página con leyenda institucional.
2. **`cedula.typ`** (`crates/api/plantillas/cedula.typ`): Cédula catastral formato DGCV-015.
3. **`no_adeudo.typ`** (`crates/api/plantillas/no_adeudo.typ`): Constancia de no adeudo predial.
4. **`recibo.typ`** (`crates/api/plantillas/recibo.typ`): Recibo oficial de pago de derechos catastrales.
5. **`orden_pago.typ`** (`crates/api/plantillas/orden_pago.typ`): Orden de pago con línea de captura bancaria y referencias SPEI/Paynet.
6. **`estadisticas.typ`** (`crates/api/plantillas/estadisticas.typ`): Reporte temático apaisado (`flipped: true`) de cobertura de servicios por colonia y tramo de calle.

---

### 5.3. Estructura de datos que recibe cada plantilla
Los datos se suministran al motor de Typst a través del diccionario de entradas de sistema (`sys.inputs` en Typst, mapeado desde un `Dict` en Rust):

#### A. Recibo Oficial (`recibo.typ` / struct `pdf::Recibo`)
```json
{
  "folio": "REC-2026-0000001",
  "ejercicio": "2026",
  "fecha": "13/11/2026 03:30",
  "tramite": "CAT-2026-000004",
  "total": "$969.98",
  "estado": "Pagado",
  "clave": "0104000101001001000008",
  "contribuyente": "Ana Pérez García",
  "curp": "PEGA900101MVZRRN09",
  "domicilio": "Benito Juárez 100, Coatzacoalcos, Ver.",
  "conceptos": [
    {
      "descripcion": "Expedición de cédula catastral",
      "clave": "TAR-CED-2026",
      "importe": "$969.98"
    }
  ],
  "con_letra": "NOVECIENTOS SESENTA Y NUEVE PESOS 98/100 M.N.",
  "forma_pago": "04/28 · Tarjeta bancaria",
  "operacion": "trbl6ulm6ehzispqqkaz",
  "autorizacion": "801585",
  "observaciones": "Ampara el trámite CAT-2026-000004.",
  "url_verificacion": "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d",
  "kid": "dev-2026-01",
  "qr": "<bytes_svg>"
}
```

#### B. Cédula Catastral (`cedula.typ` / DGCV-015)
```json
{
  "folio": "CED-2026-000123",
  "ejercicio": "2026",
  "fecha": "12/11/2026",
  "vigente_hasta": "10/02/2027",
  "lugar_fecha": "Coatzacoalcos, Ver., 12 de noviembre de 2026",
  "clave": [
    ["Z.CAT", "01"], ["MPIO", "040"], ["LOC", "0001"], ["REG", "01"],
    ["MANZ", "001"], ["LOTE", "001"], ["NIV", "00"], ["DEPTO", "00"], ["D.V.", "7"]
  ],
  "motivo": "Actualización de la información catastral, a instancia del propietario",
  "apellido_paterno": "PÉREZ",
  "apellido_materno": "GARCÍA",
  "nombres": "ANA",
  "titular": "Ana Pérez García",
  "curp": "PEGA900101MVZRRN09",
  "destino": "Habitacional",
  "calle": "Hidalgo 214",
  "colonia": "Centro",
  "codigo_postal": "96400",
  "domicilio": "Hidalgo 214, Col. Centro, C.P. 96400, Coatzacoalcos, Ver.",
  "tipo_predio": "Urbano",
  "tipo_suelo": "No aplica (urbano)",
  "tipo_registro": "Privado",
  "tipo_avaluo": "Catastral",
  "superficie": "200.00 m²",
  "coeficientes": "Frente 1.00 · Profundidad 1.00",
  "construcciones": [
    {
      "tipo": "Habitacional media (HMB)",
      "estado": "B",
      "terminacion": "C",
      "anio": "2008",
      "area": "75.00 m²"
    }
  ],
  "valor_terreno": "$300,000.00",
  "valor_construcciones": "$112,500.00",
  "valor_total": "$412,500.00",
  "fundamento": "Ley de Catastro del Estado de Veracruz, Arts. 5 fracc. XXVII, 6 inciso q y 24. Valor determinado desde el 12/11/2026.",
  "tramite": "CAT-2026-000131",
  "url_verificacion": "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d",
  "kid": "dev-2026-01",
  "qr": "<bytes_svg>"
}
```

#### C. Constancia de No Adeudo (`no_adeudo.typ`)
```json
{
  "folio": "NAD-2026-000088",
  "ejercicio": "2026",
  "fecha": "12/11/2026",
  "vigente_hasta": "11/01/2027",
  "lugar_fecha": "Coatzacoalcos, Ver., 12 de noviembre de 2026",
  "clave": "0104000101001001000007",
  "tramite": "CAT-2026-000131",
  "recibo": "REC-2026-0000459",
  "titular": "Ana Pérez García",
  "curp": "PEGA900101MVZRRN09",
  "domicilio": "Hidalgo 214, Col. Centro, C.P. 96400, Coatzacoalcos, Ver.",
  "tipo_registro": "Privado",
  "superficie": "200.00 m²",
  "hace_constar": "Que, de acuerdo con el padrón de contribuyentes del impuesto predial, el predio descrito no presenta adeudos del impuesto predial ni de derechos municipales al día 12 de noviembre de 2026.",
  "periodos": [
    {
      "ejercicio": "2025",
      "bimestres": "1 a 6",
      "importe": "$1,950.00",
      "pagado": "$1,950.00",
      "saldo": "$0.00"
    }
  ],
  "url_verificacion": "http://localhost:5173/v/01a1d405-582f-7a5c-aa4b-0cc1dec0070d",
  "kid": "dev-2026-01",
  "qr": "<bytes_svg>"
}
```

#### D. Orden de Pago (`orden_pago.typ`)
- Campos: `folio`, `ejercicio`, `linea` (ej. `"0401 2026 0000 0123"`), `emision`, `limite`, `tramite`, `concepto`, `contribuyente`, `curp`, `clave`, `total`, `paynet`, `clabe`, `url_pago`, `qr` (bytes del SVG apuntando a `url_pago`).

#### E. Reporte de Estadísticas (`estadisticas.typ`)
- Campos: `fecha`, `ejercicio`, `filtro`, `predios`, `calles_bajo`, `umbral`, `total_servicios`, `servicios` (lista de 9 nombres), `total` (lista de porcentajes), `colonias` (lista de objetos `colonia`, `predios`, `porcentajes`), `calles` (lista de objetos `calle`, `colonia`, `servicios`).

---

### 5.4. Fuentes e imágenes embebidas
- **Fuentes tipográficas** (embebidas en el binario desde `crates/api/plantillas/fuentes/`):
  1. `NotoSans-Regular.ttf`
  2. `NotoSans-Bold.ttf`
  3. `NotoSansMono-Regular.ttf`
  4. `Patria_Regular.otf` (usada exclusivamente para los títulos destacados de los documentos institucionales).
- **Imágenes**:
  - `logo.png` (`crates/api/plantillas/logo.png`): Escudo y logotipo oficial del H. Ayuntamiento de Coatzacoalcos en color blanco para contraste sobre placa de fondo guinda (`#611232`). Se resuelve en Typst mediante el cargador estático `image("logo.png")`.

---

### 5.5. Almacenamiento y subida de los PDFs generados
- **Destino del almacenamiento**:
  - Almacenamiento de objetos privado en **Cloudflare R2** vía API compatible con Amazon S3 (`crates/api/src/infra/r2.rs`), o `HashMap` en memoria si no existen credenciales configuradas (`crates/api/src/infra/archivos.rs`).
- **Rutas y llaves de almacenamiento (Storage Keys)**:
  - Cédula catastral: `emitidos/cedulas/{uuid}.pdf` (`crates/api/src/dominio/tramites/emision.rs:361`).
  - Constancia de no adeudo: `emitidos/constancias/{uuid}.pdf` (`crates/api/src/dominio/tramites/emision.rs:361`).
  - Recibo oficial de pago: `emitidos/recibos/{uuid}.pdf` (`crates/api/src/dominio/pagos/recibo.rs:109`).
- **Documentos no persistidos en almacenamiento**:
  - Las **Órdenes de Pago** y los **Reportes de Estadísticas** nunca se suben a Cloudflare R2 ni se guardan en disco; se compilan bajo demanda en la petición HTTP y se devuelven en el cuerpo de la respuesta con `Content-Type: application/pdf`.

---

# 6. Pruebas de integración en crates/api/tests (listado mecánico, NO de Gemini)

Obtenido con grep: funciones bajo #[sqlx::test]/#[tokio::test]/#[test] y los RF citados en cada archivo (máx. 3 coincidencias por archivo). Soporte común: crates/api/tests/comun/mod.rs.

### administracion.rs
RF-ADM-01 
- rf_adm_01_ciudadano_recibe_403_en_cada_endpoint
- rf_adm_01_lista_filtra_y_pagina_usuarios
- rf_adm_01_cambio_de_rol_revoca_sesiones
- rf_adm_01_bloqueo_impide_login_y_no_aplica_a_si_mismo
- rf_adm_02_bitacora_oculta_secretos
- registro_de_solicitudes_filtra_por_metodo_y_clase
- rf_adm_01_tarifa_nueva_conserva_historial
- rf_adm_01_alta_de_personal_con_invitacion
- rf_adm_01_catalogos_editables
- rf_adm_01_permisos_por_rol
- rf_adm_01_roles_creados
- rf_adm_02_verificacion_de_la_cadena
### almacen.rs

- la_transaccion_lleva_usuario_rol_y_request_id
- soltar_sin_confirmar_hace_rollback_y_confirmar_encola
### cambio_propietario.rs
RF-MOV-02 
- rf_mov_02_cambio_de_propietario_con_oposicion
### cambio_zona.rs

- cambio_de_zona_de_oficio_lo_autoriza_el_director
### conciliacion.rs
RF-PAG-07 
- rf_pag_07_conciliacion
### cuentas.rs

- alta_login_y_tokens
### editor.rs
RF-EDI-01 RF-MOV-01 
- rf_edi_alta_de_punta_a_punta
### emision.rs
RF-43 RF-44 RF-TRA-05 RF-TRA-08 
- rf_tra_05_cedula_y_constancia_firmadas_por_el_director
### estadisticas.rs
RF-EST-01 RF-EST-03 
- rf_est_01_02_03_servicios_por_colonia_y_calle
### expediente.rs
RF-DOC-01 RF-PAG-08 
- rf_doc_05_expediente_de_punta_a_punta
- rf_pag_08_exento_va_directo_a_firma
### fase0.rs

- salud_lista_responde_con_version_de_postgis
- cada_solicitud_queda_en_el_registro_con_su_ruta_como_patron
- el_registro_de_solicitudes_no_se_puede_borrar
- docs_api_openapi_json_esta_al_dia
### login.rs

- login_sesion_actual_y_logout
- cinco_fallos_bloquean_aunque_despues_acierte
- recuperar_cambia_la_clave_y_cierra_sesiones
### movimientos.rs
RF-EDI-05 RF-MOV-03 
- rf_mov_03_04_fusion_y_subdivision
- rf_mov_05_baja_sin_adeudo_y_sin_trazo
### pago_tramite.rs
RF-PAG-01 
- rf_pag_02_pagar_y_confirmar
### predios.rs
RF-MAP-03 RF-MAP-04 RF-VIN-03 
- rf_vin_03_ciudadano_ve_solo_sus_predios
- rf_map_03_tesela_filtrada_por_rol_con_cache
- rf_map_04_busqueda_paginada_del_personal
- notaria_ve_predios_de_su_instrumento
- rf_vin_02_vincular_con_curp_y_folio
- rf_vin_02_bloqueo_tras_cinco_intentos
### recibo.rs
RF-43 RF-45 RF-PAG-06 
- rf_pag_06_recibo_firmado_al_pagar
### recibos_vivienda.rs
RF-40 RF-41 
- rf_40_41_42_recibos_de_la_vivienda
### registro.rs

- registra_encola_verificacion_y_rechaza_duplicados
- reporta_todos_los_campos_invalidos_juntos
### rls.rs

- ciudadano_solo_ve_lo_suyo_y_ventanilla_todo
### roles.rs

- cada_rol_del_dominio_existe_y_sus_permisos_parsean
- adm_no_recibe_permisos_de_tramites
### sesion.rs

- permisos_por_rol_y_401_sin_sesion
### totp.rs
RF-CTA-08 
- enrola_verifica_y_bloquea
### trabajos.rs

- envia_y_marca_o_reintenta_despues
- avisos_de_tramite_por_correo
### trabajos_admin.rs

- solo_adm_administra_la_cola
- adm_lista_y_resume_sin_payload
- reintentar_un_fallido
- descartar_un_fallido_con_motivo
### tramites.rs
RF-TRA-01 
- rf_tra_01_solicitar_cedula_y_seguirla
### webhook.rs
RF-PAG-05 
- rf_pag_05_webhook_exige_basic_auth
- rf_pag_05_ping_de_verificacion
- rf_pag_05_evento_repetido_no_duplica
- rf_pag_05_conciliacion_avanza_y_nunca_retrocede
- bandeja_de_webhooks_por_rol

---

# Notas de verificación (agente puente, contrastadas con el código)

- No existe ningún tipo `RequierePermiso` en crates/api/src. Los permisos se comprueban con `Sesion::exigir` (crates/api/src/sesion.rs:38), `Sesion::exigir_personal` (sesion.rs:57) y helpers `exigir_alguno` locales en dominio/{ordenes,pagos,predios,recibos,tramites}/mod.rs.
- El único endpoint con Idempotency-Key es `POST /api/v1/tramites/{folio}/pagos` (crates/api/src/dominio/pagos/mod.rs:261-287). Verificado con grep.
- Huella de idempotencia verificada: SHA-256(alcance ‖ 0x00 ‖ serde_json::to_vec(cuerpo)) en crates/api/src/idempotencia.rs:47-52.
- JSON canónico firmado verificado: crates/core/src/firmas.rs:32-35 usa `to_value` y luego `to_vec`, sin `preserve_order` en ningún Cargo.toml. Resultado: llaves en orden alfabético, compacto y con `null` explícito.
- QR: el comentario de crates/core/src/firmas.rs:4 dice que el QR "lleva el UUID público y la firma", pero el código solo arma `{url_publica}/v/{uuid}` (dominio/pagos/recibo.rs:91, dominio/tramites/emision.rs:333). Gemini tiene razón y el comentario está desactualizado.
- Las cuentas de pruebas unitarias de crates/core (65 en total) coinciden con grep.
- TOTP (SHA1, 6 dígitos, 30 s, ±1 paso), la cookie `catastro_sesion` con sus atributos y Argon2::default() (Argon2id, m=19456, t=2, p=1) están verificados en el código.
- Los IDs de dominio del macro `id!` son `i64` (crates/core/src/macros.rs:42), no UUID. El UUID v7 se usa en sesiones, request_id y documentos públicos.
