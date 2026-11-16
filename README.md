# 🏛️ Catastro Municipal de Coatzacoalcos

> **Prototipo académico con datos ficticios · Sin validez oficial**  
> Sistema integral de gestión catastral para el H. Ayuntamiento de Coatzacoalcos, Veracruz.

---

## ✨ ¿Qué es esto?

Un sistema catastral municipal completo — desde la consulta ciudadana hasta los movimientos cartográficos — construido como proyecto escolar con arquitectura de producción real.

**184,028 predios reales** del municipio de Coatzacoalcos importados del levantamiento CAD del INEGI, con cartografía vectorial por niveles de zoom, trámites en línea, pagos, documentos firmados digitalmente y editor cartográfico.

---

## 🗺️ Stack tecnológico

| Capa | Tecnología |
|---|---|
| **Backend** | Rust · Axum 0.8 · SQLx 0.8 |
| **Base de datos** | PostgreSQL 17 + PostGIS 3.5 |
| **Tiles vectoriales** | Martin tile server (MVT) |
| **Frontend** | React 19 · TypeScript · Vite · Tailwind 4 |
| **UI** | shadcn/ui · MapLibre GL |
| **Formularios** | react-hook-form · Zod |
| **Routing & datos** | TanStack Router + TanStack Query |
| **API client** | orval (generado desde OpenAPI) |
| **Pagos** | Openpay (sandbox) |
| **Correo** | Resend |
| **Archivos** | Cloudflare R2 |
| **Contenedores** | Docker Compose |
| **Pruebas de carga** | k6 |

---

## 🏗️ Arquitectura

```
catastro-main/
├── apps/web/              # SPA React + TS (shadcn/ui + tema institucional)
├── crates/
│   ├── api/               # Axum: rutas, servicios, repos, worker, OpenAPI
│   ├── core/              # catastro-core: reglas puras sin IO (clave, CURP, valuación…)
│   └── datagen/           # Generador de 184k predios sintéticos del municipio
├── db/migrations/         # 29 migraciones SQLx (0001 → 0029)
├── tests/
│   ├── k6/                # Escenarios: humo · carga · estrés · pico · resistencia
│   └── fixtures/          # Respuestas grabadas de sandboxes
├── docs/                  # ERS, ADRs, diagramas, OpenAPI, prototipo, identidad
└── docker-compose.yml     # PostGIS · Martin · API (staging/producción)
```

### Reglas de arquitectura que no se negocian

- **API REST** bajo `/api/v1`; errores `application/problem+json` (RFC 9457) con extensión `campos`
- **RLS en cada request**: `set_config('app.usuario_id')` y `set_config('app.rol')` antes de cualquier consulta
- **UUID v7** en todas partes (`uuidv7()` en PG, `Uuid::now_v7()` en Rust)
- **Sin `f64` para dinero**: value object `Dinero` en `catastro-core`
- **Todo dato que cruza la frontera web** se valida con Zod
- **Outbox**: nada externo (Openpay, R2, Resend) con la transacción abierta; va en `auditoria.cola_trabajo`
- **Auditoría**: `auditoria.bitacora` (triggers) + `auditoria.registro_solicitud` (middleware observer)

---

## 🚀 Levantar en local

### Prerequisitos

- Docker Desktop
- Rust toolchain (`rustup`)
- Node.js 20+ y `bun`
- `make`

### Inicio rápido

```bash
# 1. Clona y configura variables de entorno
git clone https://github.com/WanderTheWeeb/catastro.git
cd catastro
cp .env.example .env   # llena DATABASE_URL, OPENPAY_*, RESEND_*, R2_*

# 2. Levanta TODO: PostGIS + datos + Martin + API + Web
make all
# API en :8080  ·  Swagger en http://localhost:8080/api/v1/docs
# Web en :5173

# 3. Seed de cuentas demo (ya incluido en make all, pero por si acaso)
make demo
```

### Comandos útiles

```bash
make dev           # Solo PostGIS + API (sin web)
make test          # Pruebas sobre BD desechable en :5433
make check         # fmt + clippy + openapi (lo que corre CI)
make openapi       # Regenera docs/api/openapi.json y .sqlx/
make psql          # Consola psql de la BD local
make logs          # Logs de todos los servicios

# Genera un TOTP para el 2FA de personal
make totp CLAVE="XXXX XXXX XXXX XXXX XXXX XXXX XXXX XXXX"

# Web (dev server con proxy /api → :8080)
cd apps/web && bun dev
```

---

## 👥 Cuentas demo

| Rol | Correo | Contraseña | 2FA |
|---|---|---|---|
| Ciudadano | `ciu@demo.catastro.example` | `demo-catastro-2026` | ❌ |
| Ventanilla | `ven@demo.catastro.example` | `demo-catastro-2026` | ✅ TOTP |
| Editor cartográfico | `edi@demo.catastro.example` | `demo-catastro-2026` | ✅ TOTP |
| Director | `dir@demo.catastro.example` | `demo-catastro-2026` | ✅ TOTP |
| Administrador | `adm@demo.catastro.example` | `demo-catastro-2026` | ✅ TOTP |

---

## 🗂️ Módulos implementados

### 🏠 Portal ciudadano
- Registro de cuenta con verificación de correo
- Consulta de predios vinculados por CURP / RFC
- Mapa interactivo de predios propios (MapLibre GL)
- Solicitud de trámites en línea: alta, baja, fusión, subdivisión, cambio de propietario
- Pago en línea (Openpay sandbox): tarjeta, SPEI, efectivo
- Documentos firmados digitalmente con QR verificable (Ed25519)
- Recibos de agua (CMAS) y luz (CFE) por vivienda
- Cédula catastral con valuación oficial (DGCV-015)
- Constancia de no adeudo

### 🏢 Personal del Ayuntamiento
- **Ventanilla**: bandeja de trámites, atención al público, generación de documentos
- **Editor cartográfico**: trazado de predios con Terra Draw, validación espacial en tiempo real (RF-EDI-03), subdivisión en hasta 50 lotes, fusión de predios colindantes
- **Visor cartográfico municipal**: mapa completo del municipio con 184k predios, búsqueda por clave/calle/titular, ficha predial al click
- **Administración**: roles personalizados con permisos granulares, bitácora de accesos, estadísticas

### 🗺️ Cartografía
- **Vector tiles MVT** servidas por Martin desde PostGIS
- Capas por nivel de zoom: municipio → regiones (AGEB) → colonias → manzanas → lotes
- 184,028 predios del municipio + 5,463 manzanas + 14,532 tramos de calle + 152 regiones
- Levantamiento CAD real de Coatzacoalcos importado de GeoJSON del INEGI
- Validación espacial: `ST_CoveredBy`, detección de traslapes, tolerancia 0.5 m

---

## 📐 Esquema de base de datos

```
esquemas PostgreSQL:
  cartografia   → predio, manzana, colonia, region, municipio, tramo, orden_trabajo
  tramites      → tramite, tramite_predio, ot_predio, evento, documento, ficha
  pagos         → orden_pago, cargo, concepto
  auditoria     → bitacora, registro_solicitud, cola_trabajo
  catalogo      → enums y catálogos
  identidad     → cuenta, sesion, permiso, rol
```

**Clave catastral de 22 dígitos:**
```
ZZ-MMM-LLLL-RR-MZM-LLL-NN-DD-V
 ↑   ↑    ↑   ↑  ↑    ↑   ↑  ↑ └─ Dígito verificador
 │   │    │   │  │    │   └──── Departamento
 │   │    │   │  │    └──────── Lote (3 dígitos)
 │   │    │   │  └───────────── Manzana (3 dígitos)
 │   │    │   └──────────────── Región (2 dígitos)
 │   │    └──────────────────── Localidad (4 dígitos)
 │   └───────────────────────── Municipio (3 dígitos)
 └───────────────────────────── Zona: 01 urbana · 02 rural (2 dígitos)
```

---

## 📡 API

- **OpenAPI / Swagger UI**: `http://localhost:8080/api/v1/docs`
- **Especificación**: [`docs/api/openapi.json`](docs/api/openapi.json)
- Generada con **utoipa 5**; cliente TypeScript + esquemas Zod generados con **orval** (nunca escritos a mano)

---

## 🔒 Seguridad

- Autenticación por cookie `HttpOnly` + 2FA TOTP para personal
- Row-Level Security (RLS) en PostgreSQL: cada query corre con el contexto del usuario autenticado
- Argon2id para contraseñas
- Ed25519 para firma digital de documentos con verificador público sin login
- Secretos solo en `.env` (en `.gitignore`); plantilla en `.env.example`
- Openpay ONLY sandbox; nunca se persisten datos de tarjeta

---

## 📋 Fases del proyecto

| # | Fase | Estado |
|---|---|---|
| 0 | Repo, entorno, Makefile, infraestructura base | ✅ |
| 1 | Datos sintéticos (datagen, 184k predios) | ✅ |
| 2 | Autenticación y sesiones | ✅ |
| 3 | Portal ciudadano – mis predios | ✅ |
| 4 | Vinculación de predios (CURP / RFC) | ✅ |
| 5 | Recibos de agua y luz por vivienda | ✅ |
| 6 | Trámites, documentos y worker de correo | ✅ |
| 7 | Pagos (Openpay sandbox) | ✅ |
| 8 | Emisión de documentos firmados (Ed25519) | ✅ |
| 9 | Editor cartográfico, movimientos, administración, estadísticas | ✅ |
| 10 | Pruebas de estrés (k6) y cierre | 🔄 En progreso |

---

## 📚 Documentación

| Documento | Ruta |
|---|---|
| Especificación de Requisitos (ERS) | [`docs/requerimientos/ERS.md`](docs/requerimientos/ERS.md) |
| Plan de implementación | [`PLAN.md`](PLAN.md) |
| Decisiones de arquitectura (ADRs) | [`docs/adr/`](docs/adr/) |
| Especificación OpenAPI | [`docs/api/openapi.json`](docs/api/openapi.json) |
| Prototipo de UI | [`docs/prototipo/`](docs/prototipo/) |
| Identidad gráfica | [`docs/identidad/`](docs/identidad/) |

---

## 🤝 Flujo de trabajo Git

- **Git Flow**: `main` ← `release/X.Y.Z` y `hotfix/X.Y.Z`; trabajo diario en `develop` → PR con squash
- **Ramas**: `feature/RF-PAG-03-spei` o `bugfix/<tema>`
- **Commits**: Conventional Commits en español (`feat(pagos): agrega cargo SPEI`)
- **Regla de oro**: pruebas en verde antes de cada commit

---

<div align="center">

**PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL**

Hecho con 🦀 Rust + ⚛️ React · H. Ayuntamiento de Coatzacoalcos · Proyecto Escolar 2026

</div>
