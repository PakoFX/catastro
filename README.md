# Catastro Municipal de Coatzacoalcos

> **PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL**
>
> Sistema de gestión catastral para el H. Ayuntamiento de Coatzacoalcos, Veracruz: desde la consulta ciudadana hasta los movimientos cartográficos, con firma digital, pagos en sandbox y auditoría encadenada.

| | |
| --- | --- |
| **En producción** | https://pakofx.online |
| **Versión** | `0.3.0` |
| **Fuente de verdad** | [`docs/requerimientos/ERS.md`](docs/requerimientos/ERS.md) |
| **Plan por fases** | [`PLAN.md`](PLAN.md) |

---

## Qué hace

**Ciudadanos y notarías**

- Cuenta con verificación de correo; el predio se vincula por CURP o RFC más el folio del último recibo predial, nunca solo por nombre.
- Mapa con sus predios y ficha catastral de cada uno.
- Cédula catastral (formato DGCV-015) y constancia de no adeudo, con expediente, revisión y pago en línea.
- Pago con tarjeta, SPEI o efectivo en tienda (Openpay en sandbox).
- Recibos de luz (CFE), agua (CMAS) y predial por vivienda.
- Documentos firmados con Ed25519 y QR, que cualquiera puede verificar sin iniciar sesión.

**Personal del Ayuntamiento**

| Rol | Qué hace |
| --- | --- |
| Ventanilla | Bandeja de trámites, revisión de documentos, órdenes de trabajo, carga de recibos por convenio |
| Editor cartográfico | Trazo con Terra Draw y validación espacial en vivo; altas, fusiones, subdivisiones y bajas |
| Director | Autoriza movimientos, firma cédulas, resuelve controversias, consulta estadísticas y bitácora |
| Cajero | Conciliación de pagos con Openpay |
| Analista | Estadísticas de cobertura de servicios, exportación a CSV y PDF |
| Administrador | Usuarios, roles personalizados, catálogos, tarifas, cola de trabajos y bitácora |

El Director y el personal con permiso tienen además un **visor municipal** (`/personal/visor-catastral`) con todos los predios, búsqueda y ficha completa.

---

## Stack

| Capa | Tecnología |
| --- | --- |
| API | C# · .NET 10 · ASP.NET Core Minimal APIs · Npgsql + Dapper · xUnit |
| Reglas de negocio | `Catastro.Core`: clave catastral, CURP/RFC, valuación, vigencias, firmas (sin IO) |
| Base de datos | PostgreSQL 17 + PostGIS 3.5, con Row-Level Security |
| Teselas | `ST_AsMVT` desde la API para predios (con RLS); Martin para capas públicas |
| Web | React 19 · TypeScript · Vite · Tailwind 4 · shadcn/ui |
| Mapa | MapLibre GL · Terra Draw |
| Datos en la web | TanStack Router y Query · react-hook-form · Zod |
| Cliente de la API | orval: hooks y esquemas Zod generados desde el contrato OpenAPI |
| Integraciones | Openpay (sandbox) · Resend (correo) · Cloudflare R2 (archivos) · Typst (PDF) |
| Despliegue | Docker Compose · Caddy · imágenes en GHCR · GitHub Actions |
| Carga | k6 |

---

## Arquitectura

Un monolito modular en C# concentra reglas, permisos y llamadas a proveedores. PostgreSQL con PostGIS es la única fuente de verdad. La API y el worker comparten binario y base de datos: la cola de trabajos vive en Postgres (`FOR UPDATE SKIP LOCKED`), sin broker aparte.

```
apps/web/              SPA React + TS
backend/
  src/Catastro.Api/    ASP.NET Core: rutas, servicios, repositorios, worker, PDF
  src/Catastro.Core/   reglas puras, con pruebas unitarias
  src/Catastro.Datagen/ generador del padrón y la cartografía de prueba
  tests/               xUnit: unitarias e integración contra PostGIS
db/migrations/         29 migraciones, solo hacia adelante
tests/k6/              Escenarios: humo, carga, estrés, pico y resistencia
tests/fixtures/        Respuestas grabadas de los sandboxes
infra/                 Compose de despliegue, Caddy, Dockerfile de la web
docs/                  ERS, ADRs, diagramas, OpenAPI, prototipo, identidad
```

### Reglas que no se negocian

- REST bajo `/api/v1`; errores en `application/problem+json` (RFC 9457) con extensión `campos`.
- Cada request abre una transacción y fija `app.usuario_id` y `app.rol` antes de cualquier consulta. Si la API olvida un filtro, RLS sigue sin devolver predios ajenos.
- Cada trámite corre completo en una transacción. Nada externo (Openpay, R2, correo) con la transacción abierta: va por el outbox en `auditoria.cola_trabajo`.
- Todo UUID es v7 (`uuidv7()` en la base, `Guid.CreateVersion7()` en C#).
- Dinero con el value object `Dinero`; nunca `double`.
- Todo dato que cruza una frontera en la web se valida con Zod.
- `docs/api/openapi.json` es el contrato: la API debe coincidir con él (lo revisa una prueba) y el cliente TypeScript y los esquemas Zod se generan de él.

---

## Datos

### Esquemas

| Esquema | Contenido |
| --- | --- |
| `catalogo` | Catálogos técnicos, tarifas y valores con vigencia (`daterange`) |
| `cartografia` | Municipio, regiones, colonias, manzanas, calles y predios con su historial de trazos |
| `padron` | Personas, propietarios, notarías, contratos de servicio, recibos e historial predial |
| `tramites` | Trámites, eventos, documentos, órdenes de trabajo y documentos emitidos |
| `pagos` | Órdenes de pago, cargos de Openpay, recibos oficiales y webhooks |
| `seguridad` | Usuarios, sesiones, roles, permisos y llaves de firma |
| `auditoria` | Bitácora con hash SHA-256 encadenado, registro de solicitudes y cola de trabajos |

### Clave catastral de 22 dígitos

```
01 040 0001 01 001 001 00 00 V
│  │   │    │  │   │   │  │  └─ dígito verificador (módulo 10)
│  │   │    │  │   │   │  └──── departamento
│  │   │    │  │   │   └─────── nivel
│  │   │    │  │   └─────────── lote
│  │   │    │  └─────────────── manzana
│  │   │    └────────────────── región
│  │   └─────────────────────── localidad (0001, cabecera)
│  └─────────────────────────── municipio (040, Coatzacoalcos)
└────────────────────────────── zona: 01 urbana, 02 rural
```

La base guarda los componentes y genera la clave como columna `UNIQUE`: no se puede guardar una clave que no corresponda a sus partes.

### Cartografía

- Manzanas, regiones (AGEB) y calles del Marco Geoestadístico 2025 de INEGI.
- 1,264 polígonos del levantamiento catastral del Fraccionamiento Paraíso, con número exterior, calle y estado físico.
- En local, `Catastro.Datagen` lotifica el resto del municipio: **184,028 predios**, 5,463 manzanas, 14,532 tramos de calle y 152 regiones, con un padrón ficticio de 141,701 personas. Producción tiene el mismo padrón ficticio, cargado el 2026-11-23.
- El mapa cambia de capa con el zoom: municipio, regiones, colonias, manzanas y, desde z 16.5, los lotes con su clave.

---

## Levantar en local

**Requisitos:** Docker Desktop, .NET 10 SDK, `bun` y `make`.

```bash
git clone https://github.com/PakoFX/catastro.git
cd catastro
cp .env.example .env     # llaves de sandbox: Openpay, Resend, R2

make all                 # PostGIS, datos, Martin, API (:8080) y web (:5173)
```

| URL | Qué es |
| --- | --- |
| http://localhost:5173 | Web (proxy `/api` hacia `:8080`) |
| http://localhost:8080/api/v1/docs | Swagger UI |
| http://localhost:8080/api/v1/salud/lista | Salud de la API y versión de PostGIS |

### Cuentas de demostración

`make demo` crea un usuario por rol con la contraseña `demo-catastro-2026` (solo local y test):

| Rol | Correo |
| --- | --- |
| Ciudadano | `ciu@demo.catastro.example` |
| Persona moral o notaría | `mor@demo.catastro.example` |
| Gestor de casos | `ges@demo.catastro.example` |
| Autorizador | `aut@demo.catastro.example` |
| Director | `dir@demo.catastro.example` |
| Cajero | `caj@demo.catastro.example` |
| Administrador | `adm@demo.catastro.example` |

Qué cambió, cómo actualizar tu copia y qué pasó con las cuentas viejas: [guía del equipo](docs/guia-equipo.md).

El personal enrola su TOTP al entrar por primera vez. Sin app autenticadora, `make totp CLAVE="..."` da el código del momento.

### Comandos

`make` sin argumentos muestra la ayuda completa.

| Comando | Para qué |
| --- | --- |
| `make dev` | PostGIS en Docker, migraciones y API con logs |
| `make datos` | Padrón y cartografía de prueba (idempotente, semilla 2026) |
| `make test` | Todas las pruebas sobre una base desechable en `:5433` |
| `make check` | Lo mismo que el CI sin base: formato, compilación sin avisos, pruebas unitarias y web |
| `make openapi` | Regenera el cliente de la web desde `docs/api/openapi.json` |
| `make psql` | Consola SQL como la API (`DUENO=1` para entrar como dueño) |
| `make estres PERFIL=humo` | Prueba de carga con k6 (`carga`, `estres`, `pico`, `resistencia`) |
| `make up`, `down`, `logs`, `ps`, `borrar` | Ciclo de vida del ambiente (`AMBIENTE=local\|test\|staging\|produccion`) |

---

## Seguridad

- Sesión opaca en cookie `HttpOnly` + `SameSite=Strict`; bloqueo tras 5 intentos fallidos.
- Contraseñas con Argon2id; TOTP obligatorio para todo el personal, con secreto cifrado AES-256-GCM.
- Permisos `recurso:acción:alcance` verificados dos veces: en la API y en PostgreSQL con RLS.
- Separación de funciones en la base: quien captura no autoriza, el editor no autoriza su trazo y el administrador no toca trámites.
- Bitácora de solo inserción con hash encadenado; `GET /api/v1/bitacora/verificacion` detecta cualquier fila alterada.
- Openpay solo en sandbox; los datos de tarjeta nunca pasan por el servidor.
- Secretos solo en `.env`, fuera del repositorio; plantilla en `.env.example`.

---

## Despliegue

`main` se despliega solo en https://pakofx.online (ADR-0004, [`docs/despliegue.md`](docs/despliegue.md)):

1. GitHub Actions compila las imágenes de la API y la web y las sube a GHCR con el SHA del commit.
2. Un runner en la VPS baja esas imágenes y corre `make desplegar`, que aplica las migraciones y levanta todo detrás de Caddy con HTTPS.

Para volver a una versión anterior: *Run workflow* en «Desplegar» con el SHA de esa versión.

---

## Flujo de trabajo

Git Flow (ADR-0003):

| Rama | Sale de | Va a | Cómo se fusiona |
| --- | --- | --- | --- |
| `feature/RF-XXX-NN-tema`, `bugfix/tema` | `develop` | `develop` | Rebase and merge (cada commit pasa las pruebas solo) |
| `release/X.Y.Z` | `develop` | `main` | Merge commit, etiqueta `vX.Y.Z` y back-merge a `develop` |
| `hotfix/X.Y.Z` | `main` | `main` | Igual que un release |

- Commits con Conventional Commits en español: `feat(pagos): agrega cargo SPEI`.
- Pruebas en verde antes de cada commit; el CI bloquea el PR si algo falla.
- Nunca push directo a `main` ni a `develop`: las dos están protegidas (PR y CI obligatorios).
- `main` es producción: solo Pako hace releases y hotfixes. Nadie más (ni su IA) fusiona hacia `main`.
- Cada cambio agrega su entrada en [`docs/registro-cambios.md`](docs/registro-cambios.md).
- El back-merge se hace desde una rama temporal creada a partir de `main`, no desde `main`: el repositorio borra la rama de origen al fusionar.

---

## Avance

| Fase | Contenido | Estado |
| --- | --- | --- |
| 0 | Repositorio, entorno, Makefile e infraestructura | Hecha |
| 1 | Datos de prueba: cartografía, padrón y cuentas demo | Hecha |
| 2 | Núcleo de la API: errores, RLS y RBAC | Hecha |
| 3 | Autenticación: registro, sesión, recuperación y TOTP | Hecha; faltan SMS, persona moral y RENAPO |
| 4 | Mapa y mis predios | Hecha |
| 5 | Recibos por vivienda | Hecha |
| 6 | Trámites y back office | Hecha |
| 7 | Pagos con Openpay sandbox | Hecha |
| 8 | Documentos firmados y verificador | Hecha |
| 9 | Editor, movimientos, estadísticas, roles y administración | Hecha; falta e.firma del personal |
| 10 | Pruebas de estrés y cierre | En curso |

---

## Documentación

| Documento | Dónde |
| --- | --- |
| Requerimientos (ERS) | [`docs/requerimientos/ERS.md`](docs/requerimientos/ERS.md) |
| Plan de implementación | [`PLAN.md`](PLAN.md) |
| Decisiones (ADR) | [`docs/adr/`](docs/adr/) |
| OpenAPI | [`docs/api/openapi.json`](docs/api/openapi.json) |
| Despliegue | [`docs/despliegue.md`](docs/despliegue.md) |
| Prototipo de interfaz | [`docs/prototipo/`](docs/prototipo/) |
| Identidad gráfica | [`docs/identidad/`](docs/identidad/) |
| Índice completo | [`docs/README.md`](docs/README.md) |

---

<div align="center">

**PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL**

H. Ayuntamiento de Coatzacoalcos · Proyecto escolar 2026

</div>
