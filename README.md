# Catastro Municipal de Coatzacoalcos

[![CI](https://github.com/PakoFX/catastro/actions/workflows/ci.yml/badge.svg?branch=develop)](https://github.com/PakoFX/catastro/actions/workflows/ci.yml)
[![Versión](https://img.shields.io/github/v/release/PakoFX/catastro?label=versi%C3%B3n)](https://github.com/PakoFX/catastro/releases)
[![En línea](https://img.shields.io/website?url=https%3A%2F%2Fpakofx.online&label=pakofx.online)](https://pakofx.online)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![React](https://img.shields.io/badge/React-TypeScript-3178C6?logo=react&logoColor=white)
![PostGIS](https://img.shields.io/badge/PostgreSQL%2017-PostGIS%203.5-336791?logo=postgresql&logoColor=white)
![MapLibre](https://img.shields.io/badge/MapLibre-3D-396CB2?logo=maplibre&logoColor=white)

> **PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL**
>
> Sistema de gestión catastral para el H. Ayuntamiento de Coatzacoalcos, Veracruz: desde la consulta ciudadana hasta los movimientos cartográficos, con firma digital, pagos en sandbox y auditoría encadenada.

| | |
| --- | --- |
| **En producción** | https://pakofx.online |
| **Versión** | `1.6.0` ([notas](docs/versiones/v1.6.0.md) · [todas las versiones](https://github.com/PakoFX/catastro/releases)) |
| **Fuente de verdad** | [`docs/requerimientos/ERS.md`](docs/requerimientos/ERS.md) |
| **Plan por fases** | [`PLAN.md`](PLAN.md) |

---

## Qué hace

**Ciudadanos, personas morales y notarías**

- Registro que no consulta ni aparta nada del padrón: la cuenta se une a su persona al probar quién es, con el folio de un recibo propio, con un Gestor o al autorizarse su alta. Se entra con correo, CURP o RFC.
- La persona moral sube sus documentos y queda limitada hasta que un Gestor la valida.
- Mapa con sus predios y ficha de cada uno. Un predio ajeno solo se ve con permiso del dueño.
- Cédula catastral (formato DGCV-015) y constancia de no adeudo, que se acepta con un código del correo.
- Alta, fusión, subdivisión, baja y cambio de propietario (compra, herencia o sentencia), con oposición del dueño.
- Pago con tarjeta, SPEI o efectivo en tienda (Openpay en sandbox), incluido el predial por bimestre.
- Documentos firmados con Ed25519 y QR, que cualquiera puede verificar sin iniciar sesión.

**Personal del Ayuntamiento**

| Rol | ¿Qué hace? |
| --- | --- |
| Gestor de casos | Toma casos, revisa documentos, valida identidades, propone cobros y valores, programa visitas, traza (Terra Draw, KML o CSV) y captura cédulas |
| Director | Autoriza, devuelve o rechaza planos, cobros, movimientos, zonas y valores; firma; resuelve controversias, discrepancias y cancelaciones; consulta estadísticas y bitácora |
| Administrador | Usuarios, roles personalizados, catálogos, tarifas, cola de trabajos y bitácora. No toca trámites ni dinero |

Nadie autoriza lo que propuso, capturó o trazó, y todo pago lo confirma Openpay ([ADR-0007](docs/adr/0007-tres-roles-y-flujos-corregidos.md)). En alta, fusión, subdivisión y cambio de propietario se paga antes de trabajar el trámite.

El Director y el personal con permiso tienen además un **visor municipal** (`/personal/visor-catastral`) con todos los predios, búsqueda y ficha completa.

### Capturas

| | |
| --- | --- |
| ![Portada pública](docs/capturas/01-portada.jpg) | ![Mis predios del ciudadano](docs/capturas/02-mis-predios.jpg) |
| Portada pública | Mis predios: lista, ficha y mapa |
| ![Vista 3D sobre el satelital](docs/capturas/03-vista-3d.jpg) | ![Visor municipal del personal](docs/capturas/04-visor-municipal.jpg) |
| Vista 3D sobre el satelital: cada predio con su volumen ilustrativo | Visor municipal del personal, por regiones |

Salen de la app local con datos ficticios. Para volver a tomarlas después de un cambio de diseño: `make all` y luego `make capturas` (con `CAPTURA_3D_BUSCAR=<clave de un predio con edificio>` para acercar la vista 3D).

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
db/migrations/         44 migraciones, solo hacia adelante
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
| `catalogo` | Catálogos técnicos, tarifas, valores con vigencia (`daterange`) y propuestas de zonas y valores |
| `cartografia` | Municipio, regiones, colonias, manzanas, calles y predios con su historial de trazos |
| `padron` | Personas, propietarios, notarías, historial predial, vínculos y permisos para ver predios ajenos |
| `tramites` | Trámites, eventos, documentos, visitas, oposiciones, órdenes de trabajo y documentos emitidos |
| `pagos` | Órdenes de pago, cargos de Openpay, recibos oficiales y webhooks |
| `seguridad` | Usuarios, sesiones, roles, permisos, validación de identidad y llaves de firma |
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
- Ajustados a OpenStreetMap (`make osm` y `make ajustar`) para que cuadren con el satelital; el original de INEGI queda en `db/inegi/crudo/`. Los datos ajustados no son oficiales de INEGI ([`db/inegi/LEEME.md`](db/inegi/LEEME.md)).
- 1,254 polígonos del levantamiento catastral del Fraccionamiento Paraíso, con número exterior, calle y estado físico. Entran completos, sin recortarse a la manzana de INEGI, y los terrenos sin uso quedan como baldíos.
- En local, `Catastro.Datagen` lotifica el resto del municipio: **184,235 predios**, 5,463 manzanas y 152 regiones, con un padrón ficticio de unas 141,800 personas. Producción tiene el padrón ficticio cargado el 2026-11-23, con la cartografía anterior al ajuste.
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

`make` necesita bash: en Windows, usa Git Bash. Sin `make` (en `cmd`), los mismos pasos están en [`AGENTS.md`](AGENTS.md#levantar-en-local). La primera vez, `make all` genera el municipio completo y tarda varios minutos.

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
| Director | `dir@demo.catastro.example` |
| Administrador | `adm@demo.catastro.example` |
| Ciudadano que aún no entrega su INE (#973) | `sinine@demo.catastro.example` |

Qué cambió, cómo actualizar tu copia y qué pasó con las cuentas viejas: [guía del equipo](docs/guia-equipo.md).

El personal enrola su TOTP al entrar por primera vez. Sin app autenticadora, `make totp CLAVE="..."` da el código del momento.

### Demostrar un pago sin llaves de Openpay

Usa una base local o de test con datos ficticios. Para emitir recibos se requiere el worker de la API activo, una llave registrada (`make demo llave` en una base nueva) y Typst. `ARCHIVOS=disco` permite conservar los PDF entre reinicios sin usar R2.

Reinicia la API con `ASPNETCORE_ENVIRONMENT=Development` en local (o `Test` en una instancia de test) y `PASARELA_COMPLETAR=1`. Puedes pasar las variables al proceso sin editar `.env`. En PowerShell, desde la raíz:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:PASARELA_COMPLETAR = '1'
$env:ARCHIVOS = 'disco'
dotnet run --project backend/src/Catastro.Api
```

Sin llaves de Openpay la API selecciona la pasarela ficticia. Para usarla en una copia que sí tiene llaves de sandbox, agrega `$env:PASARELA = 'falsa'` en la misma terminal antes de iniciar la API. El log de arranque muestra si el modo de demostración quedó activo.

1. Abre la web e inicia sesión con `ciu@demo.catastro.example` y la contraseña demo indicada arriba.
2. En **Mis trámites**, abre una cédula de ese ciudadano en **Por pagar**. Si todavía no hay una, solicita una cédula desde la cuenta demo y aprueba su expediente con la cuenta Gestor.
3. Pulsa **Pagar**, elige **Transferencia SPEI** o **Efectivo en tienda** y pulsa el botón con el importe. La cédula queda **Pagada** para que el Gestor continúe su captura.
4. Espera a que el worker emita el recibo y abre el PDF desde la confirmación. Usa otra cédula **Por pagar** para probar el otro método.

Para desactivar el modo, reinicia con `PASARELA_COMPLETAR=0`. SPEI y tienda vuelven a generar referencias pendientes. Las referencias ficticias creadas antes de activar el modo se pueden cerrar con `make pagar FOLIO=CAT-…` en local o test. Tarjeta requiere las llaves públicas para tokenizar con Openpay.js y se prueba con el flujo de Openpay Sandbox.

Para probar un cambio de propietario completo sin esperar los 15 días hábiles de oposición, `make vencer-plazo FOLIO=CAT-…` termina el plazo (solo local o test).

### Comandos

`make` sin argumentos muestra la ayuda completa.

| Comando | Para qué |
| --- | --- |
| `make dev` | PostGIS en Docker, migraciones y API con logs |
| `make datos` | Padrón y cartografía de prueba (idempotente, semilla 2026) |
| `make test` | Todas las pruebas sobre una base desechable en `:5433` |
| `make check` | Lo mismo que el CI sin base: formato, compilación sin avisos, pruebas unitarias y web |
| `make respaldar` | Copia de la base del ambiente (quedan las 5 últimas) |
| `make openapi` | Regenera el cliente de la web desde `docs/api/openapi.json` |
| `make psql` | Consola SQL como la API (`DUENO=1` para entrar como dueño) |
| `make capturas` | Vuelve a tomar las capturas del README desde la app local |
| `make estres PERFIL=humo` | Prueba de carga con k6 (`carga`, `estres`, `pico`, `resistencia`) |
| `make up`, `down`, `logs`, `ps`, `borrar` | Ciclo de vida del ambiente (`AMBIENTE=local\|test\|staging\|produccion`) |

---

## Seguridad

- Sesión opaca en cookie `HttpOnly` + `SameSite=Strict`; bloqueo tras 5 intentos fallidos.
- Contraseñas con Argon2id; TOTP obligatorio para todo el personal, con secreto cifrado AES-256-GCM.
- Permisos `recurso:acción:alcance` verificados dos veces: en la API y en PostgreSQL con RLS.
- Separación de funciones en la API y en la base: quien propone, captura o traza no autoriza, y el Administrador no toca trámites ni dinero.
- Bitácora de solo inserción con hash encadenado; `GET /api/v1/bitacora/verificacion` detecta cualquier fila alterada.
- Openpay solo en sandbox; los datos de tarjeta nunca pasan por el servidor.
- Secretos solo en `.env`, fuera del repositorio; plantilla en `.env.example`.

---

## Despliegue

`main` se despliega solo en https://pakofx.online (ADR-0004, [`docs/despliegue.md`](docs/despliegue.md)):

1. GitHub Actions compila las imágenes de la API y la web y las sube a GHCR con el SHA del commit.
2. Un runner en la VPS baja esas imágenes y corre `make desplegar`: respalda la base, aplica las migraciones y levanta todo detrás de Caddy con HTTPS. Si el respaldo falla, no despliega.

Para volver a una versión anterior: *Run workflow* en «Desplegar» con el SHA de esa versión. No deshace migraciones; revisa el plan de regreso en las notas de cada versión.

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
- A `develop` cada quien fusiona su propio PR («Rebase and merge») cuando el CI está en verde.
- `main` es producción: cualquiera del equipo puede hacer un release o un hotfix; una IA, solo cuando su persona le pide desplegar ([AGENTS.md](AGENTS.md), «Producción»).
- El PR es el registro del cambio: qué cambia, cómo se probó y qué queda en la base si se revierte.
- El back-merge se hace desde una rama temporal creada a partir de `main`, no desde `main`: el repositorio borra la rama de origen al fusionar.

---

## Avance

| Fase | Contenido | Estado |
| --- | --- | --- |
| 0 a 2 | Entorno, datos de prueba y núcleo de la API (errores, RLS y permisos) | Hechas |
| 3 | Registro, sesión, recuperación y TOTP | Hecha; faltan el código por celular y RENAPO |
| 4 a 8 | Mapa, recibos, trámites, pagos, documentos firmados y verificador | Hechas |
| 9 | Editor, movimientos, estadísticas, administración y e.firma del personal | Hecha |
| 10 | Pruebas de estrés y cierre | En curso |
| 11 a 16 | Roles y flujos del BPMN: cuentas, casos, cobros, predial, cartografía, valores y retiros | Hechas (0.8.0) |

El detalle, casilla por casilla, está en [`PLAN.md`](PLAN.md).

---

## Equipo

Cada módulo tiene un dueño; las tareas viven en los [issues](https://github.com/PakoFX/catastro/issues) y el reparto completo está en [`docs/tareas/README.md`](docs/tareas/README.md).

| Quién | Área | Módulos |
| --- | --- | --- |
| Pako ([@PakoFX](https://github.com/PakoFX)) | **Cartografía e infraestructura** (GIS · DevOps) | Mapa y 3D, editor cartográfico, valores, estadísticas, despliegue, CI y releases |
| Kat ([@KatiaChable](https://github.com/KatiaChable)) | **Frontend** (UI/UX) | Portal y diseño de todas las pantallas |
| César ([@cesar-trujillo](https://github.com/cesar-trujillo)) | **Seguridad y acceso** | Cuentas y acceso, roles y permisos, firma de documentos |
| Eve ([@EveAz-c](https://github.com/EveAz-c)) | **Padrón y movimientos** | Vinculación de predios y movimientos catastrales |
| Diony ([@DionyDRz](https://github.com/DionyDRz)) | **Trámites y documentos** | Trámites, documentos y validación |
| Miguel ([@CarMig212](https://github.com/CarMig212)) | **Operación del personal** | Casos y bandeja, administración y bitácora |
| Jessica ([@JessicaHZ](https://github.com/JessicaHZ)) | **Pagos** | Pagos y recibos, verificador público |

¿Quieres colaborar? Lee [`AGENTS.md`](AGENTS.md): cómo se levanta en local, cómo se trabaja (rama → PR → CI en verde → «Rebase and merge») y qué hacer si algo falla.

---

## Documentación

| Documento | Dónde |
| --- | --- |
| Requerimientos (ERS) | [`docs/requerimientos/ERS.md`](docs/requerimientos/ERS.md) |
| Plan de implementación | [`PLAN.md`](PLAN.md) |
| Decisiones (ADR) | [`docs/adr/`](docs/adr/) |
| Guía del equipo | [`docs/guia-equipo.md`](docs/guia-equipo.md) |
| Si algo falla | [`docs/problemas-comunes.md`](docs/problemas-comunes.md) |
| OpenAPI | [`docs/api/openapi.json`](docs/api/openapi.json) |
| Despliegue | [`docs/despliegue.md`](docs/despliegue.md) |
| Prototipo de interfaz | [`docs/prototipo/`](docs/prototipo/) |
| Identidad gráfica | [`docs/identidad/`](docs/identidad/) |
| Índice completo | [`docs/README.md`](docs/README.md) |

## Derechos

**Todos los derechos reservados.** El repositorio es público solo para consulta: no tiene licencia de uso, así que nadie puede copiar, modificar ni reutilizar su código, documentación o datos sin permiso escrito del equipo. Detalle en [`LICENSE`](LICENSE).

El nombre, el escudo, el logotipo y la identidad gráfica del **H. Ayuntamiento de Coatzacoalcos** son de sus titulares, no del equipo. Se usan solo con fines académicos; este prototipo no tiene relación, aval ni validez oficial con el Ayuntamiento. Los mapas y datos de INEGI, el INE, OpenStreetMap y Esri conservan sus propias licencias. Todos los datos de personas, predios y pagos son ficticios.

---

<div align="center">

**PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL**

H. Ayuntamiento de Coatzacoalcos · Proyecto escolar 2026

</div>
