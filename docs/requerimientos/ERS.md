# ERS · Sistema de Catastro Municipal de Coatzacoalcos

Nov 15, 2026 · @Daniel · Actualizado con la implementación completa

## 1. Introducción

El sistema es una SPA en React 19 + TypeScript con MapLibre GL, una API en C# (.NET 10, ASP.NET Core) y PostgreSQL 17 con PostGIS 3.5. Los pagos operan con Openpay en modo sandbox y las integraciones externas (Cloudflare R2, Resend, Openpay) se prueban contra servicios reales sin mocks inventados. Este documento es la fuente de verdad del proyecto.

### 1.1 Alcance

- Un solo municipio: Coatzacoalcos, Veracruz (clave 040), con 184,028 predios generados con reglas reales de la Ley de Catastro del Estado de Veracruz.
- Trámites automatizados de punta a punta: cédula catastral y constancia de no adeudo con firma digital Ed25519 y código QR verificable.
- Movimientos catastrales con flujo de autorización colegiado: alta, cambio de propietario (con controversia y oposición del dueño vigente), fusión, subdivisión (hasta 50 lotes en espiral horaria), cambio de zona y baja.
- Cartografía municipal vectorial con pirámide de visualización por zoom (10 a 20), capas de INEGI, editor cartográfico con Terra Draw y visor catastral municipal integral para Director y Personal.
- Fuera de alcance: cobro en producción bancaria real y firma electrónica avanzada (e.firma del SAT vía AC del SAT).

### 1.2 Decisiones tomadas

| Tema | Decisión | Estado |
| --- | --- | --- |
| Pasarela de pago | Openpay (BBVA): tarjeta, SPEI y efectivo en tienda (Paynet) en sandbox con re-consulta y outbox | Implementado |
| Mapa | MapLibre GL JS + teselas vectoriales MVT (`ST_AsMVT` en API y Martin para capas públicas) | Implementado |
| API | C# .NET 10 + ASP.NET Core (Minimal APIs) + Npgsql y Dapper con RLS (`set_config`); en Rust hasta la v0.3.1 (ADR-0005) | Implementado |
| Base de datos | PostgreSQL 17 + PostGIS 3.5 (29 migraciones incrementales) | Implementado |
| Frontend | React 19 + TypeScript + Vite + Tailwind 4 + shadcn/ui + TanStack Router y Query | Implementado |
| Integraciones | Sandboxes reales: Openpay, Resend (notificaciones y verificación) y Cloudflare R2 | Implementado |
| Control de versiones | Git Flow (ADR-0003): `main` (releases), `develop` (integración) y PRs con Conventional Commits | Implementado |

### 1.3 Definiciones

| Término | Significado |
| --- | --- |
| Predio | Terreno registrado con clave catastral de 22 dígitos y polígono cerrado en WGS84 |
| Manzana | Agrupación física y poligonal de predios dentro de una región catastral |
| Región catastral | Zona homogénea de la traza urbana (coincidente con AGEBs de INEGI) |
| Clave catastral | 22 dígitos: zona (2), municipio (3), localidad (4), región (2), manzana (3), lote (3), nivel (2), departamento (2) y dígito verificador (1) |
| OT | Orden de trabajo; habilita al editor cartográfico a trazar o alterar geometrías |
| MVT | Mapbox Vector Tile, formato binario de teselas vectoriales que renderiza MapLibre |
| SRID 4326 / 32615 | WGS84 para almacenamiento geográfico; UTM zona 15N para cálculo métrico de áreas |
| Visor municipal | Interfaz interactiva para Director y personal con 184k predios, búsqueda rápida y ficha predial |
| Rol personalizado | Rol administrativo con conjunto configurable de permisos `recurso:acción:alcance` |
| Línea de captura | Referencia única de pago con vigencia y desglose de tarifas |

### 1.4 Referencias

- *Sistema de Catastro Municipal de Coatzacoalcos: descripción del proyecto* (10 nov 2026), requerimientos funcionales y modelo preliminar.
- Ley de Catastro del Estado de Veracruz y su Reglamento (Gaceta Oficial núm. 227, 2006), Arts. 5, 6 y 24.

## 2. Arquitectura

Un monolito modular en Rust concentra reglas, permisos y llamadas a proveedores; PostgreSQL con PostGIS es la única fuente de verdad. Solo las capas públicas del mapa (regiones, colonias, calles) se sirven sin pasar por la API.

&#91;embedded content: arquitectura · 7 componentes, 3 sandboxes\]

El navegador habla con Openpay solo para tokenizar la tarjeta y con MapTiler para el mapa base; todo lo demás entra por Caddy hacia la API. La API y el worker comparten binario y base de datos, así que no hay broker de mensajes que operar.

## 3. Stack tecnológico

El rendimiento del mapa depende de cuántos datos viajan al navegador, no del lenguaje del frontend. Por eso la apuesta es teselas vectoriales generadas en PostGIS y servidas por la API, con un frontend en TypeScript.

### 3.1 Componentes

| Capa | Tecnología | Para qué |
| --- | --- | --- |
| SPA | React + TypeScript + Vite, TanStack Router y TanStack Query, Tailwind | Pantallas, formularios, caché de datos del servidor |
| Mapa | MapLibre GL JS + Terra Draw | Render WebGL de capas; trazo y edición de polígonos |
| API | C# .NET 10, ASP.NET Core (Minimal APIs), Npgsql + Dapper, contrato OpenAPI (`docs/api/openapi.json`) con Swagger UI | Endpoints REST, RBAC, reglas de negocio |
| Teselas | `ST_AsMVT` desde la API para capas con permisos; [Martin](https://github.com/maplibre/martin) para capas públicas (regiones, colonias, calles) | Mandar al navegador solo lo visible en cada zoom |
| Datos | PostgreSQL 17 + PostGIS 3.5, `btree_gist`, `pgcrypto`, `citext` | Datos, geometrías, restricciones de no traslape |
| Trabajos en segundo plano | Worker en el mismo proceso de la API (`BackgroundService`), cola en Postgres con `FOR UPDATE SKIP LOCKED` | Vencimientos, conciliación de pagos, validación de documentos |
| Archivos | Cloudflare R2 (API compatible con S3), un bucket por ambiente (ADR-0001) | Expedientes, PDFs emitidos |
| PDF y QR | Typst como proceso externo (`TYPST_BIN` o la imagen oficial `ghcr.io/typst/typst`) + QRCoder | Cédula DGCV-015, constancia y recibo con QR |
| Observabilidad | `ILogger` de ASP.NET Core + OpenTelemetry, Prometheus, Grafana | Latencias, errores, consultas lentas |
| Pruebas de carga | k6 | Escenarios de estrés (sección 10) |
| Entorno | Docker Compose; Caddy como proxy inverso con HTTPS | Mismo entorno para los 7 integrantes |

### 3.2 ¿Y WASM?

No en el MVP. MapLibre ya pinta con WebGL y decodifica las teselas en Web Workers, así que un frontend en WASM no acelera el mapa: solo añade un puente WASM↔JS alrededor de una librería JavaScript.

Los cuellos de botella reales son tres, y cada uno tiene su solución fuera del frontend:

1. Volumen de geometrías: teselas vectoriales por zoom en lugar de GeoJSON completo.
2. Consultas espaciales: índices GiST y geometría simplificada por zoom en PostGIS.
3. Listas largas en el panel de capas: virtualización de listas (TanStack Virtual) y paginación en la API.

WASM entra solo si el perfilado demuestra un cómputo pesado en el cliente, por ejemplo validar traslapes mientras el editor dibuja. En ese caso esa lógica se compila a WASM y se usa desde un Web Worker.

### 3.3 Núcleo compartido `Catastro.Core`

Una biblioteca de C# (`backend/src/Catastro.Core`) sin dependencias de red ni de base de datos con la lógica que debe ser idéntica en todos lados: dígito verificador de la clave catastral, validación estructural de CURP y RFC, fórmula de valuación y reglas de vigencia. La API la usa directamente; la web repite las validaciones de formulario en `apps/web/src/lib/esquemas/comunes.ts`, con pruebas de los mismos casos.

## 4. Roles y control de acceso (RBAC)

> Cambia con la sección 14 (ADR-0006), que manda al cerrar cada fase.

Los 8 roles del PDF se implementan como permisos con alcance, verificados dos veces: en la API (extractor de Axum por endpoint) y en PostgreSQL con Row-Level Security. Si un bug en la API olvida un filtro, la base de datos sigue sin devolver predios ajenos.

### 4.1 Matriz de permisos

✔ = permitido. "Propios" = predios vinculados a la persona; "instrumento" = predios de los instrumentos públicos en que interviene la notaría.

| Permiso | CIU | NOT | VEN | EDI | DIR | CAJ | ANA | ADM |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Ver predios en mapa | Propios | Instrumento | ✔ | ✔ | ✔ | — | ✔ | — |
| Solicitar cédula y no adeudo | Propios | Instrumento | ✔ a nombre de | — | — | — | — | — |
| Subir documentos | ✔ | ✔ | ✔ | — | — | — | — | — |
| Pagar en línea | ✔ | ✔ | — | — | — | — | — | — |
| Revisar documentos (manual) | — | — | ✔ | — | — | — | — | — |
| Editar cédula antes de emitir | — | — | ✔ | — | ✔ | — | — | — |
| Firmar y emitir cédula | — | — | — | — | ✔ | — | — | — |
| Abrir orden de trabajo | — | — | ✔ | — | — | — | — | — |
| Trazar polígonos | — | — | — | Con OT abierta | — | — | — | — |
| Autorizar alta, baja, fusión, subdivisión, cambio de zona | — | — | — | — | ✔ | — | — | — |
| Resolver controversias | — | — | — | — | ✔ | — | — | — |
| Conciliar pagos y cancelar recibos | — | — | — | — | — | ✔ | — | — |
| Ver estadísticas y exportar | — | — | — | — | ✔ | — | ✔ | — |
| Usuarios, roles, catálogos, tarifas | — | — | — | — | — | — | — | ✔ |
| Consultar bitácora | — | — | — | — | ✔ | — | — | ✔ |

### 4.2 Separación de funciones

Se validan en el dominio y con restricciones `CHECK` en la base de datos, no solo en la interfaz:

- Quien captura un movimiento no lo autoriza: `autorizado_por <> capturado_por`.
- El editor no autoriza sus propios trazos.
- El administrador no autoriza trámites: ve trámites y reasigna casos (`tramite:ver:todos`, `caso:reasignar:todos`, ADR-0011) y ve el mapa del personal y los recibos del predio (`predio:ver:todos`, MIG-19), pero no pide, firma ni autoriza, y cada asignación queda en la bitácora.
- El cajero no puede cancelar un recibo que él mismo emitió sin justificación registrada.

### 4.3 Implementación

- Permisos como cadenas canónicas `recurso:acción:alcance` (por ejemplo `predio:ver:propios`, `predio:ver:todos`, `movimiento:autorizar:todos`), guardados en `seguridad.permiso` y asociados a cada rol en `seguridad.rol_permiso`, tanto a los 8 roles de sistema como a los personalizados.
- **Roles personalizados (migración 0027):** no hay tablas aparte: viven en `seguridad.rol` junto a los 8 de sistema, con una columna `base` que dice de cuál de los 8 parten (en los de sistema, `base` es su propia clave). El Administrador puede crear perfiles con nombre y descripción propia (ej. "Coordinador de Cartografía", "Auditor Externo") asignando subconjuntos específicos de permisos. La `base` decide qué ve en la base de datos (RLS lee el rol base) y qué pasos del flujo puede dar.
- Cada request abre una transacción con `SET LOCAL app.usuario_id` y `SET LOCAL app.rol` antes de cualquier consulta; las políticas RLS de `cartografia.predio`, `padron.propietario_predio`, `padron.persona`, `tramites.tramite` y `tramites.documento` leen esas variables en el motor de PostgreSQL.
- Sesiones del lado del servidor en cookie `HttpOnly` + `SameSite=Strict`; expiración por inactividad y renovación de token.
- Segundo factor TOTP obligatorio para todo el personal (`VEN`, `EDI`, `DIR`, `CAJ`, `ANA`, `ADM` y roles personalizados) con códigos de 6 dígitos validados mediante HMAC-SHA1 (RFC 6238).

## 5. Requerimientos funcionales

> Cambia con la sección 14 (ADR-0006), que manda al cerrar cada fase.

Son 59 requerimientos en 10 módulos (con la adición del Visor Catastral Municipal RF-MAP-06 y la extensión de roles personalizados), todos armonizados con la Ley de Catastro y el flujo de trabajo real. Cada ID se usa como referencia en issues, ramas y pruebas.

### 5.1 Cuentas y acceso (CTA)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-CTA-01 | Registro de persona física (nombre, apellidos, CURP, RFC opcional, correo, celular). Si el correo ya tiene cuenta, la pantalla de registro lo dice y a la dueña le llega un aviso por correo; lo mismo con una CURP ya probada por otra cuenta (la del representante de una persona moral no cuenta). Un celular o un RFC que ya tiene otra cuenta tampoco dejan seguir: la pantalla lo dice en su campo, sin correo (petición del profe, 10 dic 2026, #606). A cada cuenta le llega un aviso de esos cada 15 minutos, y desde una misma IP se aceptan 30 registros cada 10 minutos y 60 inicios de sesión por minuto (#767). El nombre admite 100 caracteres y la razón social 200, sin caracteres ocultos; el celular no empieza con 0 (#623). El registro pide también la INE por los dos lados (dos fotos o un PDF; en la persona moral, la del representante legal): sin ella no se envía, y se guarda con la cuenta recién creada mediante un token de un solo uso que dura 60 minutos. Si no se pudo guardar, la cuenta se crea igual y la pantalla pide subirla en «Mi identidad» (#966) | M |
| RF-CTA-02 | Registro de persona moral (razón social, RFC de 12, representante con CURP) | M |
| RF-CTA-03 | Contraseña de al menos 12 caracteres, que no sean uno solo repetido, hash Argon2id | M |
| RF-CTA-04 | Verificación de correo con enlace de 24 h y de celular con código de 6 dígitos | M |
| RF-CTA-05 | Validación de CURP: estructura, dígito verificador, coherencia con fecha y sexo, y consulta a RENAPO vía proveedor (Didit). La consulta corre en la cola después del registro; si RENAPO no tiene la CURP o está dada de baja, la identidad no se puede validar; si el nombre no coincide o el proveedor no responde, decide el Gestor | M |
| RF-CTA-06 | Bloqueo tras 5 intentos fallidos | M |
| RF-CTA-07 | Recuperación con enlace de un solo uso de 30 min + código por celular | M |
| RF-CTA-08 | Segundo factor TOTP para personal y acciones sensibles | M |
| RF-CTA-09 | Registro sin predios permitido | M |

### 5.2 Vinculación de predios (VIN)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-VIN-01 | Vincular por CURP o RFC del propietario, nunca solo por nombre. El ciudadano solo vincula predios a su nombre: no ve predios de otras personas por ninguna vía, y con datos ajenos recibe la misma respuesta que con un folio que no coincide; lo único ajeno que ve son los documentos de un trámite por el verificador con QR (RF-ADM-03). La persona moral sí puede: si son de otra persona, el dueño tiene que aceptarlo desde su cuenta (como en RF-MOR-03); antes no se muestra ningún dato (cambio del 13 dic 2026, #959) | M |
| RF-VIN-02 | Pedir un dato que solo el dueño conoce (folio del último recibo predial, en mayúsculas o minúsculas). Solo con la identidad de la cuenta validada (RF-CTA-16): entonces sus predios del padrón aparecen solos, sin folio, y vincular queda para el predio a su nombre que no apareció (la persona moral, también para el de otra persona) | M |
| RF-VIN-03 | Con varios predios, el ciudadano elige uno por trámite. Un predio que aún no está a nombre de nadie (alta sin autorizar o sin dueño en el padrón) no admite ningún trámite: la pantalla dice el motivo y qué hacer en lugar de las opciones, y la API responde 409 con el mismo motivo. El que espera que un Gestor apruebe el vínculo (RF-VIN-05) tampoco. Con un cambio de propietario en curso no se inicia fusión, subdivisión ni baja (cambio del 16 dic 2026, #1135). Cada movimiento se confirma una sola vez, en su propia pantalla: si ya se eligió el trámite, elegir el predio la abre directo. Dos solicitudes iguales no crean dos trámites: la API responde 409 con el folio abierto; en el alta, iguales son las de la misma cuenta con el mismo tipo, superficie, colonia, domicilio y punto (#1130) | M |
| RF-VIN-04 | Copropiedad: titular de mayor porción + «y copropietario(s)» | M |

### 5.3 Documentos y validación (DOC)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-DOC-01 | Expediente por trámite con requisitos según tipo de persona (catálogo `tipo_documento`). Los requisitos quedan fijos al crear el trámite: un cambio del catálogo solo alcanza a los nuevos. El alta también recibe, sin exigirlo, el plano topográfico con cuadro de construcción (`PLANO_TOPOGRAFICO`); si no hay plano, las medidas se toman en la visita. El instrumento público o la carta poder notariada (`CARTA_PODER`) solo se le pide a la persona moral o notaría que tramita (RF-MOR-04 y 05); la persona física no tramita sobre predios ajenos (RF-VIN-01) y no lo ve (cambio del 14 dic 2026, #989). Ningún trámite pide la INE ni la CURP: se entregan y se validan al crear la cuenta (RF-CTA-01 y 16). La constancia de una persona física queda sin documentos (cambio del 14 dic 2026, #986) | M |
| RF-DOC-02 | Estados: Pendiente, Aprobado automático, En revisión manual, Rechazado, Vencido | M |
| RF-DOC-03 | Validación de la INE en los trámites creados antes del 14 dic 2026, que la conservan en su expediente; los nuevos no la piden (#986) y la de la cuenta la revisa el Gestor al validar la identidad (RF-CTA-16). La INE se sube por los dos lados (dos fotos que la web une, o un PDF): la revisión lee el QR de servicios del reverso (CIC e identificador del ciudadano; los otros dos QR van cifrados para la app del INE), o el Gestor los escribe, y consulta la vigencia al proveedor. La CURP y el nombre del frente se leen con OCR en el navegador; el Gestor los compara con la credencial y corrige, y el sistema dice si son los de la cuenta que pidió el trámite (los del titular, si la cuenta es de una empresa). El resultado informa: el documento lo aprueba o rechaza el Gestor. Los datos de la credencial no se guardan. Hoy responde un simulador que solo acepta CIC de prueba (§9.1) | M |
| RF-DOC-04 | Lo que el sistema ya tiene (predial, cédula del año, INE de la cuenta) se consulta, no se pide. El catálogo lo marca (`tipo_documento.consulta_sistema`): no puede ser requisito ni pedirlo el Gestor, y el expediente muestra el estado del predial a quien puede ver el predio | M |
| RF-DOC-08 | Lo ya entregado no se vuelve a pedir (decisión de Evelyn, 12 dic 2026, #918). Al abrir un trámite propio se reutiliza: de «Mi identidad», el acta constitutiva y el poder de la persona moral, si su validación está aprobada o en revisión; de un trámite anterior del mismo solicitante, titular y predio, la escritura y el croquis ya aprobados y vigentes. El expediente dice de dónde salió cada uno («Mi identidad» o el folio del trámite), conserva esa versión y el Gestor la revisa en el trámite nuevo (cotejo y vigencia). Se pide de nuevo solo si falta, fue observada o rechazada, venció, el Gestor la solicita (RF-CAS-02) o es de otra persona (carta poder, solo la persona moral) | M |
| RF-DOC-05 | Revisión manual de ventanilla con motivo de rechazo obligatorio. Mientras el trámite siga en revisión, lo aprobado por error se rechaza y un rechazo por error se deshace (si el solicitante no subió otro archivo); queda en el historial de revisiones. Rechazar un documento no pasa el trámite a observaciones: con todo revisado, el Gestor (también uno que no lleva el caso pero revisó documentos en esa revisión, ADR-0008) envía todas las observaciones juntas; con todo aprobado el trámite avanza solo (#1049) | M |
| RF-DOC-06 | El titular del documento de propiedad debe coincidir con el titular del trámite | M |
| RF-DOC-07 | Historial de revisión por documento: quién aprobó o rechazó, cuándo y el motivo. Varios Gestores pueden revisar documentos del mismo trámite sin cambiar al responsable del caso | M |

### 5.4 Trámites (TRA)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-TRA-01 | Solicitar cédula catastral por predio | M |
| RF-TRA-02 | Solicitar constancia de no adeudo por predio | M |
| RF-TRA-03 | Folio y acuse de recibido con sello digital. El acuse se emite al enviar el expediente a revisión, con lo que se anexó (cambio del 15 dic 2026). La pantalla pregunta en qué va (listo, preparando, fallido o sin acuse): si falla, o tarda más de 2 minutos, el mismo botón pasa a «Reintentar acuse de recibo» (en el fallo encola otro intento). (#1140) | M |
| RF-TRA-04 | Fecha límite a 15 días hábiles (calendario de inhábiles configurable). Un día inhábil nuevo dentro del plazo recorre la fecha límite de los trámites abiertos; quitarlo no la acorta | M |
| RF-TRA-05 | Cédula generada en el orden exacto del formato DGCV-015 | M |
| RF-TRA-06 | Valuación: terreno = superficie × valor unitario × coeficientes; construcción = Σ área × valor por tipo × deméritos; sin valor autorizado = provisional. La superficie es la del plano autorizado (`superficie_calc_m2`); sin plano, o en un departamento (nivel distinto de `00`, que comparte el polígono del terreno), la de la escritura. La cédula y la constancia de no adeudo imprimen esa misma superficie | M |
| RF-TRA-07 | Cédula inmutable al emitirse; corregir = reexpedir y sustituir | M |
| RF-TRA-08 | Vigencia: cédula 90 días, no adeudo 60 días; aviso antes de descargar | M |
| RF-TRA-09 | Emisión solo con pago confirmado y expediente aprobado | M |

### 5.5 Pagos (PAG)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-PAG-01 | Orden de pago por trámite pagable, con monto desde `tarifa` vigente. La pantalla de pago y la orden muestran conceptos, subtotal, impuestos y total | M |
| RF-PAG-02 | Cobro con tarjeta (token de Openpay.js, nunca datos de tarjeta en el servidor) | M |
| RF-PAG-03 | Cobro por SPEI con CLABE de referencia | M |
| RF-PAG-04 | Cobro en efectivo en tienda (Paynet) con código de barras y fecha límite | M |
| RF-PAG-05 | Confirmación por webhook idempotente; nunca por el redirect del navegador. Como en el sandbox nadie deposita ni paga en tienda, un SPEI o pago en tienda abierto se da por pagado cuando el ciudadano toca «Ya pagué» | M |
| RF-PAG-06 | Recibo oficial con folio, conceptos, subtotal, impuestos, total, firma y QR | M |
| RF-PAG-07 | Conciliación diaria contra la API de Openpay y cancelación con justificación | M |
| RF-PAG-08 | Exentos (municipal, ejido, institución) no generan orden de pago | M |

**Desglose del cobro (RF-PAG-01, RF-PAG-06 y RF-PAG-09).** El subtotal reúne los importes de los conceptos y el total incorpora los impuestos aplicables. Para los derechos municipales del prototipo se muestra «IVA: No aplica (derecho municipal)». El predial permanece como concepto de cobro por bimestre, con sus recargos, descuentos y abonos anteriores cuando correspondan. Su línea de IVA indica «No aplica (impuesto predial)». El catálogo actual no agrega impuestos al subtotal. La pantalla y los PDF usan los importes del servidor. [Ley del Impuesto al Valor Agregado, artículo 3](https://portalhcd.diputados.gob.mx/LeyesBiblio/PortalWeb/Leyes/Vigentes/PDF/77_230421.pdf#page=8)

### 5.6 Mapa (MAP)

| ID | Requerimiento | Prioridad | Estado |
| --- | --- | --- | --- |
| RF-MAP-01 | Mapa base plano y satelital conmutables. Visto desde arriba es plano; el volumen 3D solo aparece al inclinar la cámara (RF-MAP-07, ADR-0009) | M | Implementado |
| RF-MAP-02 | Pirámide de visualización jerárquica por zoom: límite municipal (z < 12.5), regiones/AGEBs (z 12–14), colonias (z 10–15.5), manzanas y sus números (z 15.5–16.5), lotes catastrales MVT con RLS (z ≥ 16.5) y etiquetas de número de lote (z ≥ 18); calles con grosor interpolado dinámico | M | Implementado |
| RF-MAP-03 | Al iniciar sesión se abre el mapa filtrado en el servidor según rol (ciudadano solo sus predios, notaría sus instrumentos, personal con cobertura total) | M | Implementado |
| RF-MAP-04 | Búsqueda por clave catastral de 22 dígitos, propietario/titular, calle y colonia; filtros por zona, uso y tipo de registro | M | Implementado |
| RF-MAP-05 | Botón Agregar predio que abre el trámite de alta | M | Implementado |
| RF-MAP-06 | Visor cartográfico municipal integral para Director y personal (`/personal/visor-catastral`), con navegación fluida sobre los 184k predios, selección de lote con resaltado en mapa, panel desplegable de `FichaPredio` (datos técnicos, clave, titular, superficie, valor) y buscador unificado. Quien administra usuarios elige además a un ciudadano o persona moral: el mapa encuadra sus predios y, al elegir uno, ve sus propietarios anteriores (historial) y todo lo que esa cuenta pidió del predio, con los casos abiertos primero (Gestor y días hábiles que quedan) y, por trámite, cuándo lo pidió, cuándo se le pidió pagar y cuánto, cuándo pagó y con qué, cuándo se le entregó el documento y el total pagado (cambio del 12 dic 2026, #915) | M | Implementado |
| RF-MAP-07 | Vista 3D al inclinar la cámara más de 20° en «Mis predios» y en el visor municipal. Plano muestra cuerpos de color sólido por categoría desde z13, con huellas simplificadas de z13 a z15. Satelital usa desde z13 los mismos colores y piezas que de cerca: los conjuntos precalculados con sus piezas completas (nivel `alto`) en todo zoom y cada lote con un cuerpo dentro de su retiro. En z13 y z14 el área geométrica mínima es de 400 m² y 175 m². De z13 a z15 se priorizan hasta 3 000, 2 000 y 750 lotes por área. Plano conserva los cuerpos al acercarse. Desde z16 Satelital añade el detalle de cada lote, con franjas de ventanas en torres, elementos de la fachada y cubierta de casas, y modelos de escuelas, comercios y conjuntos. En los lotes armados en vivo (sin caché), las casas menores de 90 m² geométricos admiten el nivel medio en z17 y desde z18 se añaden fachadas de plantas superiores y detalles secundarios. Se precalculan las piezas de escuelas, campus, plazas, fraccionamientos y lotes modelables de más de 5 000 m² registrados o geométricos, que se envían completas (nivel `alto`) en todo zoom. En z16 y z17, el tope de detalle (96 lotes en z16 y 128 en z17) y la simplificación aplican solo a lo que se arma en vivo (sin caché); los lotes restantes reciben un cuerpo. Ambos caminos respetan la RLS. Los campus admiten hasta 11 edificios de aulas. Los conjuntos armados en vivo se agrupan en hasta 16 filas en z16 y z17 y hasta 40 desde z18; los precalculados se envían completos (hasta 40 filas) en todo zoom. Los baldíos quedan planos. De z13 a z15 el límite es de 500 000 bytes y 1 s por tesela. En una pantalla de 5×3 teselas del centro, z14 y z15 tienen un objetivo de hasta 150 KB por tesela en promedio. De z16 a z18 el objetivo con alcance DIR es de hasta 400 000 bytes por tesela y 6 s acumulados por zoom, con un máximo de 0.8 s por tesela en z16 y z17. La caché busca menos de 0.3 s por lote y una carga inicial de menos de 1 min para el padrón de 190 000 predios (ADR-0009, migración 0053) | S | Implementado |

### 5.7 Editor cartográfico (EDI)

| ID | Requerimiento | Prioridad | Estado |
| --- | --- | --- | --- |
| RF-EDI-01 | Trazo por coordenadas y a mano con Terra Draw, solo con orden de trabajo (OT) abierta | M | Implementado |
| RF-EDI-02 | Coordenadas en WGS84 (SRID 4326); cálculo geométrico de área y distancias en UTM 15N (SRID 32615) | M | Implementado |
| RF-EDI-03 | Validación espacial en vivo: polígono cerrado sin auto-intersección, dentro del límite municipal, 100 % cubierto por una manzana (`ST_CoveredBy`) y sin traslape con predios activos (`ST_Relate`), salvo los excluidos por la OT. En un alta rural fuera de la mancha urbana, puede validarse con un sector 900–999 previsto para la autorización | M | Implementado |
| RF-EDI-04 | Trazo en borrador hasta autorización del Director y asignación formal de clave | M | Implementado |
| RF-EDI-05 | Numeración automática de lotes en espiral horaria dentro de la manzana a partir del centroide para subdivisiones | S | Implementado |

### 5.8 Movimientos catastrales (MOV)

| ID | Requerimiento | Prioridad | Estado |
| --- | --- | --- | --- |
| RF-MOV-01 | Alta: validación documental y espacial, predio en estado `en_tramite` hasta autorización del Director con clave asignada. El ciudadano marca su terreno en el mapa (o dice que no puede) y la colonia sale sola del punto; si elige otra que no le queda a 50 m o menos, se le dice cuál es. Un punto fuera del municipio (en el mar o en otro municipio, según el límite de INEGI con 50 m de tolerancia) no se acepta y se explica; uno dentro del municipio que no cae en ninguna colonia sí, con un aviso, y la colonia queda por definir: al autorizar toma la del trazo si cae en una. La superficie de la escritura es opcional: si falta, se mide en la visita y al autorizar queda la del trazo (cambio del 16 dic 2026, #1139). Sin punto, elige la colonia. Con el punto, elige su calle entre las del mapa a 400 m o menos (una vez cada nombre) y, si quiere, las dos calles entre las que está; si su calle no aparece, la escribe (#506). El número exterior va aparte (con al menos un dígito, o «Sin número») y, al autorizar, queda como número del predio (#1173); el interior es opcional. Puede declarar qué hay en el terreno. El Gestor ve la calle declarada y un aviso si el lote trazado da a otra. El Gestor captura los datos oficiales. Al autorizar, el predio recibe su predial del año, desde el bimestre en curso, salvo que sea exento (RF-PAG-09, #1168). Si falta una manzana, el Gestor puede guardar el lote y proponer su manzana desde el editor (RF-VAL-01) | M | Implementado |
| RF-MOV-02 | Cambio de propietario con historial; apertura de periodo de oposición de 15 días hábiles (solo se opone el dueño vigente del predio, o cada copropietario; los vecinos no); cada persona se opone una vez y el Director no autoriza hasta que venza el plazo y se resuelvan todas; ante oposición formal pasa a estado `en_controversia` para resolución del Director. Al abrirse el plazo se avisa por correo al dueño vigente, y al autorizarse el cambio se le avisa también (#921) | M | Implementado |
| RF-MOV-03 | Fusión de dos o más predios colindantes del mismo propietario y sin adeudo predial. La unión cierra huecos de hasta 1 m dentro de la manzana común y excluye los predios ajenos vigentes de nivel `00`. El trazo se compara con esa unión. El área faltante y la excedente admiten cada una hasta el 0.5 % del área de la unión, con una tolerancia mínima de 1 m². Se conserva la clave catastral del lote menor y los demás pasan a `baja`. La superficie resultante es la del trazo autorizado. Con predial pendiente en cualquiera de ellos no se pide ni se autoriza. Al autorizar, el predio que resulta recibe los bimestres del año que le falten, desde el que está en curso (RF-PAG-09, #1158) | M | Implementado |
| RF-MOV-04 | Subdivisión: división de un predio madre activo en hasta 50 lotes nuevos; suma de superficies de lotes hijos validada contra la madre con tolerancia técnica; asignación de nuevas claves consecutivas. Si la madre debe predial no se pide ni se autoriza: hay que ponerse al corriente, la deuda no pasa a los lotes. Al autorizar, cada lote nace con su predial del año, desde el bimestre en curso (RF-PAG-09, #1158) | M | Implementado |
| RF-MOV-05 | Baja: nunca permitida si el predio presenta adeudos fiscales; en copropiedad la pide cualquiera de los dueños, porque solo procede por una causa administrativa y el Director decide (#641); no se borra físicamente (`estado = 'baja'`); genera ficha catastral histórica con causa | M | Implementado |
| RF-MOV-06 | Bienes de dominio público municipal, ejidales e institucionales: registro y modificación restringido a perfil Director (el Gestor propone el cambio de clasificación con motivo; solo el Director lo aprueba o lo rechaza, y hasta entonces el predio no cambia) | M | Implementado |
| RF-MOV-07 | Cambio de zona de oficio: reasignación de zona urbana (`01`) a rural (`02`) o viceversa a nivel predio con justificación técnica registrada en bitácora | M | Implementado |
| RF-MOV-12 | Historial de cada predio: dueños vigentes y anteriores (porcentaje, desde, hasta y folio del trámite que los hizo dueños) y movimientos catastrales (alta, cambio de propietario, fusión, subdivisión, baja y cambio de zona) con su estado y fechas. El personal lo ve completo; el ciudadano ve abreviado el nombre de los demás dueños («Juan P. L.»), el folio solo de sus trámites y, de los movimientos ajenos, solo los emitidos (decisión de Evelyn, 6 dic 2026) | S | Implementado |

### 5.9 Estadísticas (EST)

| ID | Requerimiento | Prioridad | Estado |
| --- | --- | --- | --- |
| RF-EST-01 | Porcentaje de cobertura de servicios básicos (agua potable, drenaje, luz, pavimento, alumbrado) por colonia y tramo de calle | M | Implementado |
| RF-EST-02 | Ranking de colonias y calles con rezago de servicios y mapa temático coroplético interactivo | S | Implementado |
| RF-EST-03 | Exportación de padrón e indicadores de servicio a formatos CSV y reportes en PDF | S | Implementado |
| RF-EST-04 | Adeudo del predial por colonia (predios con adeudo, monto sin lo prescrito) con mapa coroplético, filtrable por zona y uso, con CSV y PDF | S | Implementado |
| RF-EST-05 | Recaudación de pagos confirmados por mes y método de pago en un rango de meses, con totales, CSV y PDF | S | Implementado |
| RF-EST-06 | Trámites por tipo y estado con mediana y promedio de días de atención de los terminados, en un rango de fechas, con CSV y PDF | S | Implementado |

### 5.10 Administración y bitácora (ADM)

| ID | Requerimiento | Prioridad | Estado |
| --- | --- | --- | --- |
| RF-ADM-01 | CRUD de usuarios, asignación de roles base, creación de roles personalizados (`identidad.rol_personalizado`) con matriz granular de permisos, catálogos (los días inhábiles se registran sueltos o por periodo, de lunes a viernes; cambio del 12 dic 2026, #929) y tarifas con vigencia temporal (`daterange`) | M | Implementado |
| RF-ADM-02 | Bitácora de auditoría inmutable de solo inserción con hash encadenado SHA-256 sobre cédulas, geometrías, pagos y cambios de roles | M | Implementado |
| RF-ADM-03 | Verificador público descentralizado por código QR: reporte en tiempo real de estado vigente, vencido, sustituido o cancelado sin requerir sesión | M | Implementado |

## 6. Modelo de datos

El esquema tiene 50 tablas en 7 esquemas de PostgreSQL y ya corre: el DDL completo se cargó y sus reglas se probaron en un Postgres local (archivo `schema.sql`, entregado aparte). Las reglas críticas viven en la base de datos, no solo en la API.

### 6.1 Núcleo catastral y padrón

```mermaid
erDiagram
    MUNICIPIO ||--o{ LOCALIDAD : tiene
    REGION ||--o{ MANZANA : contiene
    MANZANA ||--o{ PREDIO : contiene
    COLONIA ||--o{ PREDIO : ubica
    CALLE ||--o{ TRAMO_CALLE : tiene
    TRAMO_CALLE ||--o{ VALOR_SUELO : "valor por vigencia"
    TRAMO_CALLE ||--o{ SERVICIO_TRAMO : registra
    TRAMO_CALLE ||--o{ PREDIO : "da frente"
    PREDIO ||--o{ CONSTRUCCION : tiene
    PREDIO ||--o{ PREDIO_GEOM_HIST : "versiones de trazo"
    PREDIO ||--o{ PREDIO_COEFICIENTE : "merito/demerito"
    COEFICIENTE ||--o{ PREDIO_COEFICIENTE : aplica
    TIPOLOGIA ||--o{ CONSTRUCCION : clasifica
    TIPOLOGIA ||--o{ VALOR_CONSTRUCCION : "valor por vigencia"
    PERSONA ||--o{ PROPIETARIO_PREDIO : "es titular"
    PREDIO ||--o{ PROPIETARIO_PREDIO : "pertenece a"
    PERSONA |o--o{ PERSONA : "representa a (moral)"
    PERSONA ||--o{ NOTARIA : "titular de"
    NOTARIA ||--o{ INSTRUMENTO_PUBLICO : otorga
    INSTRUMENTO_PUBLICO ||--o{ INSTRUMENTO_PREDIO : ampara
    PREDIO ||--o{ INSTRUMENTO_PREDIO : "objeto de"
    PREDIO ||--o{ HISTORIAL_PREDIAL : tiene
```

### 6.2 Trámites, pagos y seguridad

```mermaid
erDiagram
    PERSONA ||--o| USUARIO : "tiene cuenta"
    ROL ||--o{ USUARIO : asigna
    ROL ||--o{ ROL_PERMISO : otorga
    PERMISO ||--o{ ROL_PERMISO : "incluido en"
    USUARIO ||--o{ SESION : inicia
    USUARIO ||--o{ TRAMITE : solicita
    PERSONA ||--o{ TRAMITE : "a nombre de"
    INSTRUMENTO_PUBLICO |o--o{ TRAMITE : respalda
    TRAMITE ||--o{ TRAMITE_PREDIO : afecta
    PREDIO ||--o{ TRAMITE_PREDIO : "origen/resultado"
    TRAMITE ||--o{ TRAMITE_EVENTO : "cambia de estado"
    TRAMITE ||--o| ACUSE_SOLICITUD : recibe
    TRAMITE ||--o{ DOCUMENTO : adjunta
    TIPO_DOCUMENTO ||--o{ DOCUMENTO : clasifica
    DOCUMENTO ||--o{ VALIDACION_EXTERNA : "consulta proveedor"
    TRAMITE ||--o{ ORDEN_TRABAJO : ordena
    ORDEN_TRABAJO ||--o{ OT_PREDIO : "traza en borrador"
    TRAMITE ||--o{ FICHA_CATASTRAL : origina
    TRAMITE ||--o| CEDULA_CATASTRAL : genera
    CEDULA_CATASTRAL |o--o| CEDULA_CATASTRAL : sustituye
    TRAMITE ||--o| CONSTANCIA_NO_ADEUDO : genera
    TRAMITE ||--o{ ORDEN_PAGO : genera
    ORDEN_PAGO ||--|{ ORDEN_PAGO_CONCEPTO : desglosa
    TARIFA ||--o{ ORDEN_PAGO_CONCEPTO : "precio de"
    ORDEN_PAGO ||--o{ PAGO : "se liquida con"
    PAGO ||--o| RECIBO_OFICIAL : respalda
    RECIBO_OFICIAL |o--o| CEDULA_CATASTRAL : ampara
    RECIBO_OFICIAL |o--o| CONSTANCIA_NO_ADEUDO : ampara
    WEBHOOK_EVENTO }o--|| PAGO : "notifica (por openpay_id)"
```

### 6.3 Cambios respecto al modelo del PDF

| Cambio | Por qué |
| --- | --- |
| Siete esquemas: `catalogo`, `cartografia`, `padron`, `tramites`, `pagos`, `seguridad`, `auditoria` | Permisos por esquema y módulos claros en el código |
| Clave catastral como componentes + columna generada de 22 dígitos, `UNIQUE` | Imposible guardar una clave que no corresponda a sus partes |
| `predio_geom_hist` con rango de vigencia y exclusión de traslape temporal | Cada trazo anterior queda consultable con la OT que lo cambió |
| Vigencias con `daterange` + `EXCLUDE USING gist` en tarifas, valores de suelo y construcción | Nunca dos tarifas o valores vigentes para el mismo concepto y fecha |
| `notaria`, `instrumento_publico`, `instrumento_predio` | El rol NOT necesita un alcance real de predios (Art. 24) |
| `tramite_evento` | Historial completo de la máquina de estados, con usuario y motivo |
| `validacion_externa` | Cada llamada a un proveedor sandbox queda con respuesta y latencia |
| `orden_pago_concepto`, `webhook_evento` | Desglose del recibo e idempotencia de webhooks de Openpay |
| Cédula con columnas clave + `datos_formato jsonb` del DGCV-015 | Consultas rápidas y el PDF se regenera idéntico desde el snapshot |
| `codigo_verificacion uuid` en cédula, constancia y recibo | El QR nunca expone IDs internos |
| `cola_trabajo` | Trabajos en segundo plano sin Redis ni broker extra |

### 6.4 Reglas que hace cumplir la base de datos

Probadas en el Postgres local; cada una rechazó el caso inválido y aceptó el válido.

| Regla | Mecanismo |
| --- | --- |
| CURP y RFC con formato válido; persona moral con RFC de 12 y representante | `CHECK` con expresión regular |
| Predio activo siempre con clave y geometría; tipo de suelo solo en rurales | `CHECK` |
| Quien atiende o solicita no autoriza; el editor no autoriza su trazo | `CHECK` de separación de funciones |
| Porcentajes de copropiedad vigentes ≤ 100 | Trigger de restricción diferido al `COMMIT` |
| Cédula emitida inmutable; solo cambia de vigente a vencida, sustituida o cancelada | Trigger `BEFORE UPDATE OR DELETE` |
| Una sola cédula vigente por predio; la nueva sustituye a la anterior | Índice único parcial + trigger |
| Vigencia exacta de 90 y 60 días | `CHECK` sobre la fecha de emisión en hora de México |
| Bitácora de solo inserción con hash SHA-256 encadenado | Triggers + `pgcrypto` |
| Ciudadano y notaría solo ven sus predios; sin contexto no se ve nada | Row-Level Security |
| Predio dentro del municipio y de su manzana, sin traslape de interiores | Trigger con `ST_CoveredBy` y `ST_Relate(…, '2********')` |

La validación se ejecuta en el contenedor oficial `postgis/postgis:17-3.5` con PostGIS 3.5 habilitado. Las pruebas de integración en `tests/` verifican el comportamiento de RLS, triggers de auditoría, funciones espaciales y restricciones de integridad.

### 6.5 Supuestos confirmados e implementados

Todos los supuestos abiertos fueron confirmados e implementados en `catastro-core` y en las migraciones de PostgreSQL:

- **Estructura fija de la Clave Catastral de 22 dígitos:**
  - Zona (2): `01` urbana, `02` rural
  - Municipio (3): `040` (Coatzacoalcos)
  - Localidad (4): `0001` (Cabecera municipal de Coatzacoalcos)
  - Región (2): `01` a `99` (mapeada a las regiones catastrales / AGEB)
  - Manzana (3): `001` a `999` (polígonos en `cartografia.manzana`)
  - Lote (3): `001` a `999` (asignado correlativamente o en espiral horaria RF-EDI-05)
  - Nivel (2): `00` por defecto en predios sobre suelo natural
  - Departamento (2): `00` por defecto en predios unifamiliares
  - Dígito Verificador (1): Calculado mediante algoritmo ponderado Módulo 10 en `catastro-core::clave::calcular_dv_mod10`. Columna generada `clave_catastral` en `cartografia.predio` con índice `UNIQUE`.
- **Catálogos técnicos:** Normalizados en el esquema `catalogo` (`catalogo.estado_conservacion`, `catalogo.terminacion_obra`, `catalogo.tipo_predio`, `catalogo.uso_suelo`).
- **Restricción de predios rurales:** Se formalizó la regla `CHECK (estado_fisico IS NULL OR tipo_predio <> 'rural')`; los predios rurales no registran estado físico urbano de conservación.
- **Valuación oficial DGCV-015:** Implementada en `catastro-core::valuacion` con tabla de valores unitarios de terreno por tramo de calle y valores de tipologías de construcción vigentes con `daterange`.

### 6.6 Vistas de lectura

Las vistas normales no aceleran nada por sí solas: Postgres las expande como si fueran la consulta escrita a mano. Sirven para que la API haga una sola consulta por pantalla y no repita uniones. Lo que sí acelera son las vistas materializadas, que guardan el resultado ya calculado, así que solo se usan donde un dato algo atrasado no rompe ninguna regla legal (archivo `views.sql`, probado en el Postgres local).

| Vista | Tipo | Para qué pantalla | Actualización |
| --- | --- | --- | --- |
| `cartografia.v_predio_ficha` | Normal, respeta RLS | Panel del predio en el mapa, búsqueda, cédula | En vivo |
| `cartografia.v_mis_predios` | Normal, respeta RLS | Lista del ciudadano con su cédula vigente | En vivo |
| `tramites.v_bandeja` | Normal | Bandeja de ventanilla: titular, claves, documentos por revisar | En vivo |
| `tramites.v_verificador_publico` | Normal, `security_barrier` | Escaneo del QR sin sesión: tipo, folio, estado, vigencia | En vivo |
| `padron.mv_adeudo_predio` | Materializada | Saldo predial en ficha y en constancia de no adeudo | Al terminar cada carga de Tesorería |
| `cartografia.mv_servicios_predio` | Materializada (una fila por predio activo, filtrable por zona y uso) | Estadísticas y ranking del Director y ANA | Cada noche y al capturar servicios |

Reglas para cualquier vista nueva:

- Toda vista que lea `predio` lleva `security_invoker = true`. Sin eso corre con los permisos de su dueño y se salta el RLS: en la prueba, el ciudadano vio 2 predios en vez de su único predio.
- Las vistas materializadas no tienen RLS: solo agregados o datos que el rol ya puede ver, y la API las sirve únicamente a DIR y ANA.
- Ninguna regla legal lee una vista materializada si su fuente cambia en línea. El adeudo sí puede, porque su fuente solo cambia con la carga de Tesorería y la vista se refresca en esa misma carga.
- El refresco va con `REFRESH MATERIALIZED VIEW CONCURRENTLY` desde el worker, para no bloquear a quien esté leyendo.

## 7. Flujos principales

Un trámite solo se da por pagado cuando la API confirma el cargo directamente con Openpay; ni el redirect del navegador ni el cuerpo del webhook bastan. Los webhooks de Openpay se autentican solo con usuario y contraseña (Basic Auth) y no traen firma, por eso la API vuelve a consultar el cargo.

### 7.1 Pago con tarjeta en Openpay

```mermaid
sequenceDiagram
    autonumber
    actor C as Ciudadano
    participant S as SPA (React)
    participant JS as Openpay.js
    participant A as API (Axum)
    participant DB as PostgreSQL
    participant O as Openpay sandbox
    C->>S: Pagar cédula (tarjeta)
    S->>A: POST /tramites/{id}/orden-pago
    A->>DB: crea orden_pago (order_id único, monto de tarifa vigente)
    A-->>S: order_id, monto
    S->>JS: tokenizar tarjeta + device_session_id
    JS->>O: datos de tarjeta (nunca pasan por la API)
    O-->>JS: token_id
    S->>A: POST /pagos {order_id, token_id, device_session_id}
    A->>O: POST /charges {method: card, order_id, use_3d_secure}
    O-->>A: charge_pending + URL de 3D Secure
    A->>DB: pago in_progress
    A-->>S: redirect 3DS
    C->>O: autentica 3D Secure
    O->>A: webhook charge.succeeded
    A->>A: valida Basic Auth del webhook
    A->>DB: INSERT webhook_evento (UNIQUE tipo+openpay_id)
    A-->>O: 200 OK inmediato
    A->>O: GET /charges/{id} (confirmar, no confiar en el cuerpo)
    A->>DB: TX: pago completed, orden pagada, recibo_oficial, trámite pagado, bitácora
    S->>A: GET /tramites/{id} (polling o SSE)
    A-->>S: estado pagado + recibo con QR
```

SPEI y efectivo siguen el mismo camino desde el paso 8, sin tokenización: la API crea el cargo con `method: bank_account` (Openpay devuelve CLABE y convenio) o `method: store` con `due_date` (devuelve referencia y código de barras). La confirmación llega después por webhook, segundos para SPEI y horas para efectivo.

### 7.2 Cédula catastral de punta a punta

```mermaid
sequenceDiagram
    autonumber
    actor C as Ciudadano
    participant A as API (Axum)
    participant W as Worker
    participant P as Proveedores sandbox
    actor V as Ventanilla
    actor D as Director
    C->>A: Solicita cédula del predio (2FA)
    A->>A: valida que el predio sea suyo (RLS)
    A-->>C: folio + lista de requisitos
    C->>A: Sube documentos
    A->>W: encola validar_documento
    W->>P: CURP / INE / QR del documento
    P-->>W: coincide / no coincide
    alt todo coincide
        W->>A: documentos aprobado_automatico
    else algo no cuadra
        W->>A: en_revision_manual
        V->>A: aprueba o rechaza con motivo
    end
    A-->>C: expediente aprobado, pagar
    Note over C,A: flujo de pago (7.1)
    A->>A: calcula valuación con catastro-core
    V->>A: revisa y corrige datos antes de emitir
    D->>A: firma (2FA)
    A->>A: genera PDF DGCV-015 con QR + marca de agua
    A-->>C: cédula vigente 90 días
```

### 7.3 Alta de predio

```mermaid
sequenceDiagram
    autonumber
    actor C as Ciudadano
    actor V as Ventanilla
    actor E as Editor
    actor D as Director
    participant A as API + PostGIS
    C->>A: Agregar predio (documentos de propiedad)
    A->>A: titular del documento = titular del trámite
    V->>A: revisa expediente y abre orden de trabajo
    E->>A: traza polígono en borrador (solo con OT abierta)
    A->>A: dentro del municipio y manzana, sin traslape
    alt traslape o fuera de límite
        A-->>E: rechaza trazo con predio en conflicto
    end
    E->>A: envía a autorización
    D->>A: autoriza (no puede ser el editor ni quien abrió la OT)
    A->>A: asigna clave de 22 dígitos + dígito verificador
    A->>A: predio activo, ficha catastral, bitácora
    A-->>C: predio visible en su mapa
```

Fusión y subdivisión reutilizan este flujo: la OT lleva varios predios en `ot_predio` con rol origen o resultado, y la autorización del Director aplica todos los cambios en una sola transacción.

Cuando falta una manzana, el Gestor puede dibujar su perímetro y proponerla desde la OT. El lote queda en borrador hasta que el Director apruebe la manzana en Zonas y valores. También puede proponerla sin OT desde «Crear manzana nueva» en Zonas y valores. En esa pantalla dibuja el perímetro o lo importa de KML, CSV o un cuadro de construcción. En ambos casos puede elegir una región existente y se sugiere el siguiente número libre.
Si la manzana queda a 1 km o menos de la región elegida, el Gestor puede proponer que se amplíe para cubrirla. También puede proponer una región nueva en la zona de la región que elija (se sugiere la más cercana), indicar el tipo de zona y darle un nombre opcional. En la región nueva, la manzana recibe el número 001.
El Director decide la región y la manzana juntas. Si rechaza la propuesta, la cartografía queda sin cambios.
Para un alta rural fuera de la mancha urbana, el Director registra el sector 900–999 al autorizar la OT, en la misma transacción que activa el predio y asigna su clave.

## 8. Máquinas de estado

> Cambia con la sección 14 (ADR-0006), que manda al cerrar cada fase.

Cada estado es un `ENUM` en la base de datos y cada transición pasa por una sola función del dominio en Rust que valida el par (estado actual, evento) y escribe `tramite_evento`. Una transición que no aparece aquí es un error 409.

### 8.1 Trámite

```mermaid
stateDiagram-v2
    [*] --> recibido
    recibido --> en_revision : ciudadano envía, con los obligatorios completos
    en_revision --> observaciones : faltan o rechazados
    observaciones --> en_revision : ciudadano corrige y lo envía
    en_revision --> por_pagar : expediente aprobado, o constancia sin documentos
    en_revision --> por_autorizar : exento
    por_pagar --> pagado : webhook confirmado
    por_pagar --> vencido : orden expirada
    pagado --> por_autorizar : solo; la cédula y el trazo del alta, fusión o subdivisión, cuando el Gestor los envía
    pagado --> emitido : constancia sin adeudo, sola con la firma del sistema
    por_autorizar --> pagado : Director regresa el trazo
    por_autorizar --> emitido : Director firma
    por_autorizar --> observaciones : Director regresa
    por_autorizar --> pagado : Director devuelve al Gestor la cédula o el cambio de propietario
    por_autorizar --> en_revision : Director devuelve la baja o lo exento
    por_autorizar --> vencido : alta sin pagar la diferencia en 15 días hábiles
    pagado --> observaciones : Gestor pide un documento del movimiento devuelto
    en_revision --> rechazado
    recibido --> cancelado : ciudadano cancela
    en_revision --> cancelado : ciudadano cancela, antes de 1 h y sin Gestor
    observaciones --> vencido : 15 días hábiles sin respuesta
    emitido --> [*]
    rechazado --> [*]
    vencido --> [*]
    cancelado --> [*]
```

Se agregaron dos estados al PDF: `por_pagar` (expediente listo, falta el pago) y `por_autorizar` (pagado o exento, falta la firma del Director). Sin ellos, "Pagado" mezclaba dos esperas distintas.

**Constancia de no adeudo sin firma del Director (#1068; cambio del 15 dic 2026).**
- La constancia solo certifica que el predial está al corriente. Al confirmarse el pago, en la misma transacción, el sistema revisa otra vez que el predio tenga clave y no deba predial y la pasa de `pagado` a `emitido`. Se firma con la llave del sistema, la misma del recibo y el acuse, y lleva su QR. Nadie la autoriza.
- Si al confirmarse el pago el predio debe predial o no tiene clave, pasa a `por_autorizar` y la decide el Director, como antes.
- La exenta (no paga) y la que el Director regresó a corregir y vuelve ya pagada siguen esperando su firma.

**Diferencia del alta sin pagar (#490; acordado con Pako el 10 dic 2026).**
- Si el lote medido es más grande que lo pagado (RF-MOV-08), el Director autoriza el cobro de la diferencia y el solicitante tiene 15 días hábiles para pagarla, hasta el fin del último día.
- Si no la paga, el trámite pasa de `por_autorizar` a `vencido`: se cancelan la orden de pago, la orden de trabajo y el borrador del predio. Lo pagado no se devuelve, porque el levantamiento ya se hizo.
- La orden de pago y el correo le explican por qué se le cobra y el plazo.

**El predio en el historial de trámites (#1116; cambio del 16 dic 2026).**
- Cada trámite guarda la clave catastral y la dirección de su predio, y las actualiza si el predio cambia de clave o de dirección (el último dato conocido). Así «Mis trámites» y el detalle del trámite dicen sobre qué predio fue, aunque el solicitante ya no lo vea: lo vendió, se dio de baja, se fusionó o se subdividió.
- Debajo va, en gris, por qué ya no lo ve: «Ya no está vinculado a tu cuenta», «Transferido a otro propietario» o «Predio dado de baja». Si no hay ningún dato, dice «Predio no disponible».
- La ficha del predio sigue protegida por el RLS: solo se guardan esos dos textos, y el motivo se le dice solo a quien pidió el trámite. El documento emitido se sigue descargando.

**Envío a revisión (DIO-11; cambio del 9 dic 2026).**
- Subir el último documento obligatorio no cambia el estado: el solicitante pulsa «Enviar a revisión». Hasta entonces el trámite sigue en `recibido` y puede subir opcionales (por ejemplo, el plano topográfico del alta) o cancelar.
- La constancia, además, tiene que estar aceptada con su código (RF-TRA-12).
- La constancia de una persona física no lleva documentos (#986; cambio del 14 dic 2026): al enviarla pasa por `en_revision` y el sistema la sigue en el mismo paso a `por_pagar` o, si el predio es exento, a `por_autorizar`. No espera a un Gestor. Si el predio debe predial, no se envía. Ya pagada se emite sola (#1068); la exenta la firma o la rechaza el Director, y no hay documento que regresar.
- El reparto de casos (RF-CAS-05) ocurre al enviar. La fecha límite (RF-TRA-04) sigue contando desde la solicitud, como dice el acuse.
- El acuse (RF-TRA-03) se emite al enviar, no al solicitar (cambio del 15 dic 2026): antes salía con el expediente vacío y decía «Sin anexar» aunque luego se anexara todo. Ahora dice qué se anexó y en qué estado iba cada documento. Mientras el trámite está en `recibido` no hay acuse; un trámite cancelado antes de enviarse no lo tiene. El alta de oficio (RF-MOV-10) lo recibe al pasar a Dirección; el predial no lleva acuse.
- En `observaciones` es igual (#993; cambio del 14 dic 2026): lo corregido espera, se puede cambiar o quitar, y el trámite vuelve a `en_revision` cuando el solicitante pulsa «Enviar a revisión». Lo vencido se reemplaza antes de enviar. El plazo de 15 días hábiles corre hasta el envío.
- Si el Gestor retira lo que pidió y no queda nada por corregir, el trámite vuelve solo a `en_revision`, salvo que haya correcciones sin enviar.
- Avanzan sin ese paso los bienes exentos que abre el Gestor (RF-MOV-10).

**Cancelación por el solicitante (DIO-12; cambio del 9 dic 2026).**
- En `recibido`, siempre.
- En `en_revision`, hasta una hora después de enviarlo (según el historial), mientras ningún Gestor lleve el caso y no haya cobros propuestos. Si volvió a revisión desde otro estado, ya no.
- Después lo resuelve el Gestor con un rechazo con motivo; lo pagado, con rechazo y devolución (G13).

**Sin acceso al predio (#634; cambio del 10 dic 2026).**
- Para subir, enviar o pagar una cédula o una constancia, quien la pidió tiene que seguir viendo el predio. Lo deja de ver si le retiran el seguimiento (RF-MOR-03) o si se autoriza un cambio de propietario (RF-MOV-11).
- Si ya no lo ve, el trámite se cancela con el motivo «Quien lo pidió ya no tiene acceso al predio» (evento del sistema) y la respuesta es 404, como con cualquier predio ajeno. Aplica en `recibido`, `en_revision`, `observaciones` y `por_pagar`.
- Ya pagado no se cancela solo: lo resuelve el personal.

**Cédula (BPMN G7 y D2; cambio del 6 dic 2026, ver §14.3).**
- Al pagarse no pasa sola a firma: se queda en `pagado` con el Gestor, que guarda la captura (RF-TRA-11) y la envía a firma.
- La cédula exenta espera en `en_revision`, con el expediente aprobado, hasta que el Gestor la envía.
- Sin captura no se envía ni se firma.
- El Director no la regresa a observaciones: se la devuelve al Gestor con motivo (a `pagado`, o a `en_revision` si es exenta), y la captura se vuelve a editar.
- Ya enviada a firma, la captura no se toca.
- Lo que se corrige después de pagarse vuelve a `por_autorizar` sin cobrarse otra vez.

**Baja y cambio de propietario devueltos (RF-CAS-04, #236; acordado con Evelyn el 9 dic 2026).**
- No tienen trazo: el Director no los regresa al editor, los devuelve al Gestor con motivo. La baja vuelve a `en_revision`; el cambio de propietario, a `pagado` (sin otro cobro), o a `en_revision` si es exento.
- Su orden de trabajo queda `devuelta`; es la misma orden, y vuelve a `por_autorizar` cuando el Gestor la reenvía. Aprobar otra vez el expediente no abre otra orden.
- El Gestor no edita los datos del trámite: pide al solicitante el documento que haga falta (uno nuevo, o que corrija uno ya aprobado) y el trámite pasa a `observaciones`.
- Con una oposición sin resolver no se devuelve. El plazo de oposición sigue corriendo y el dueño se puede oponer mientras la orden está devuelta.
- Si el solicitante no corrige y el trámite vence en `observaciones`, la orden devuelta se cancela con el motivo del vencimiento. Mientras está devuelta nadie rechaza el trámite: el Gestor lo reenvía y el Director decide.

### 8.2 Documento

```mermaid
stateDiagram-v2
    [*] --> pendiente
    pendiente --> validando : worker toma el trabajo
    validando --> aprobado_automatico : proveedor coincide
    validando --> en_revision_manual : no coincide o sin validador
    validando --> en_revision_manual : timeout del proveedor
    en_revision_manual --> aprobado_manual : ventanilla aprueba
    en_revision_manual --> rechazado : ventanilla rechaza con motivo
    aprobado_automatico --> vencido : pasa su vigencia
    aprobado_manual --> vencido : pasa su vigencia
    rechazado --> [*]
    vencido --> [*]
```

Una falla del proveedor nunca rechaza un documento: lo manda a revisión manual.

### 8.3 Orden de pago y cargo

```mermaid
stateDiagram-v2
    state "Orden de pago" as OP {
        [*] --> pendiente
        pendiente --> pagada : un cargo completed
        pendiente --> expirada : pasa fecha_limite
        pendiente --> cancelada : cajero con justificación
    }
    state "Cargo Openpay" as CG {
        [*] --> in_progress : SPEI o efectivo
        [*] --> charge_pending : tarjeta con 3D Secure
        charge_pending --> completed : autenticación aprobada
        charge_pending --> failed : autenticación rechazada
        in_progress --> completed : charge.succeeded
        in_progress --> failed : charge.failed
        in_progress --> cancelled : charge.cancelled
        completed --> refunded : charge.refunded
    }
```

Los estados del cargo usan los mismos nombres que Openpay para que la conciliación compare sin traducir.
Si la API solo registró un estado abierto y Openpay ya confirma la devolución, la conciliación registra el estado `refunded` observado. La pasarela pudo completar y devolver el cargo entre dos consultas.

### 8.4 Predio

```mermaid
stateDiagram-v2
    [*] --> en_tramite : alta o subdivisión
    en_tramite --> activo : Director autoriza y asigna clave
    activo --> en_controversia : oposición a cambio de propietario
    en_controversia --> activo : Director resuelve
    activo --> baja : fusión, subdivisión o baja sin adeudo
    baja --> [*]
```

## 9. Integraciones externas y sandboxes

Cada integración va detrás de un *trait* de Rust con un adaptador contra el sandbox real del proveedor. Los servicios de gobierno (RENAPO, INE) no tienen API pública, así que se consumen a través de un proveedor de verificación que sí ofrece sandbox o ambiente demo.

### 9.1 Mapa de integraciones

| Integración | Proveedor propuesto | Ambiente de pruebas | Qué se prueba |
| --- | --- | --- | --- |
| Pagos | [Openpay](https://site.openpay.mx/en/docs/api) | Sandbox `sandbox-api.openpay.mx` con dashboard propio y [tarjetas de prueba](https://documents.openpay.mx/en/docs/testing.html) | Tarjeta con 3D Secure, SPEI, efectivo en tienda, webhooks, reembolsos |
| CURP contra RENAPO | [Didit](https://docs.didit.me/standalone-apis/database-validation) (elegido en #212; [Argos](https://developers.argosidentity.com/es/verify/curp_verifier/overview) no tiene sandbox: su prueba son 10 consultas reales al mes) | Llave de sandbox `sk_test_…`: no consulta el registro ni cobra y siempre responde coincidencia; sin llave, un doble con CURP de prueba | Coincide, nombre distinto, no existe, dada de baja, timeout |
| INE contra Lista Nominal | [Verifik](https://docs.verifik.co/identity/mexico-ine/) o [Incode](https://developer.incode.com/api-reference/api-validate-ine/) | Verifik publica *fixtures* de sandbox; Incode tiene ambiente demo | Vigente, no vigente, no encontrada y sin respuesta. Sin proveedor elegido ni llave, `VerificadorIneSimulado` responde con los CIC inventados 900000001 a 900000004, en ese orden |
| Acta de nacimiento | Sin proveedor con sandbox público encontrado | — | Se lee el QR o el folio, se valida el CURP del acta contra RENAPO y el resto va a revisión manual |
| SMS (código de 6 dígitos) | [Twilio](https://www.twilio.com/docs/iam/test-credentials) | Credenciales de prueba + números mágicos: no envían ni cobran | Envío exitoso, número inválido, no enrutable |
| Correo | Resend (ADR-0002) | Llave de prueba en local; doble falso en pruebas | Verificación de 24 h, recuperación de 30 min |
| Mapa base y satelital | [MapTiler](https://www.maptiler.com/cloud/terms/) | Plan gratuito: uso no comercial y de I+D | Estilos plano y satélite en MapLibre |
| Archivos | Cloudflare R2 (API de S3) | Bucket `catastro-local`; doble falso en pruebas | Subida firmada, descarga firmada, hash |

### 9.2 Reglas para todas las integraciones

- Llaves de sandbox en variables de entorno, nunca en el repo; un archivo `.env.example` documenta cada una.
- Cada llamada guarda request ID, resultado y latencia en `validacion_externa` (o `pago` / `webhook_evento` para Openpay).
- *Timeout* de 5 s y reintentos con *backoff* exponencial desde la cola de trabajos, nunca dentro del request del usuario.
- Si un proveedor falla, el documento pasa a revisión manual; nunca se aprueba ni se rechaza por una falla técnica.

### 9.3 Cómo se prueba sin quemar los sandboxes

| Nivel | Contra qué | Cuándo |
| --- | --- | --- |
| Unitarias | Respuestas grabadas del sandbox real (archivos JSON en `tests/fixtures`) | Cada commit |
| Contrato | Sandbox real de cada proveedor | Cada noche y antes de cada release |
| End-to-end | Sandbox real, flujo completo en navegador con Playwright | Antes de cada demo |
| Carga y estrés | Servidor *stub* que imita latencias del sandbox | Sección 10 |

Las respuestas grabadas no son mocks inventados: se capturan del sandbox real y se regeneran cuando la prueba de contrato detecta un cambio. Las pruebas de carga no pueden ir contra los sandboxes porque tienen límites de uso y los términos de los proveedores no lo permiten.

## 10. Rendimiento y pruebas de estrés

El sistema pasa si aguanta 200 usuarios simultáneos con teselas en p95 < 150 ms y cero pagos duplicados bajo ráfagas de webhooks. Los números de esta sección son objetivos que propone el equipo, no mediciones; se ajustan después de la primera corrida.

### 10.1 Estrategia de rendimiento del mapa

- **Ciudadano y notaría:** reciben sus pocos lotes como GeoJSON en una sola respuesta. Al inclinar la cámara, «Mis predios» muestra los cuerpos de las teselas desde z13 en Plano y las piezas desde z16 en Satelital.
- **Roles que ven todo:** teselas MVT por zoom desde `cartografia.mvt_predios`, con cuerpos (Plano) y piezas (Satelital) desde z13, polígonos de predios desde z15 y detalle por lote desde z16. La geometría se simplifica en los niveles de menor detalle.
- **Capas públicas** (regiones, colonias, calles): Martin directo a PostGIS, con caché HTTP de larga duración.
- **Caché de teselas** por (capa, z, x, y, alcance del rol) en memoria de la API; cuando cambia un predio se invalidan solo las teselas que toca su caja envolvente.
- **Panel de capas tipo Figma:** lista virtualizada y paginada; nunca se pintan miles de filas en el DOM.

### 10.2 Objetivos de servicio

| Operación | p95 | p99 | Errores |
| --- | --- | --- | --- |
| Tesela de predios sin caché | < 150 ms | < 400 ms | < 0.5 % |
| Tesela de predios con caché | < 20 ms | < 50 ms | < 0.1 % |
| Lectura de la API (predio, trámite, búsqueda) | < 200 ms | < 500 ms | < 0.5 % |
| Escritura (crear trámite, subir documento) | < 400 ms | < 1 s | < 0.5 % |
| Guardar trazo con validación de traslape | < 300 ms | < 800 ms | < 0.5 % |
| Respuesta a webhook de Openpay | < 100 ms | < 250 ms | 0 % |
| PDF de cédula (en segundo plano) | < 2 s | < 5 s | < 0.5 % |
| Primer render del mapa en laptop de gama media | < 2.5 s | — | — |

### 10.3 Padrón municipal masivo (crates/datagen)

El generador masivo en Rust (`crates/datagen`) puebla la base de datos con el padrón territorial completo y real de Coatzacoalcos:

- **184,028 predios** (urbanos y rurales con polígonos cerrados, clave de 22 dígitos única, superficie y valuación oficial).
- **5,463 manzanas** y **152 regiones catastrales** derivadas del Marco Geoestadístico 2025 del INEGI.
- **14,532 tramos de calle** con nombres oficiales y valores unitarios de suelo vigentes.
- **Estrategia de carga híbrida (`reales.rs`):**
  1. *Levantamiento CAD oficial:* Se importaron los polígonos del Fraccionamiento Paraíso (`db/predios_coatza_poligonos.geojson`), registrando los lotes marcados como `INDEFINIDO` como baldíos de uso indefinido. Donde el levantamiento cubre la mayor parte de una manzana, la manzana se arma con sus lotes; la cartografía de INEGI se ajusta antes a OpenStreetMap para que cuadre con el satelital (`db/inegi/ajustar.sql`).
  2. *Lotificación Voronoi masiva:* En el resto de las manzanas urbanas y rurales del municipio, un algoritmo de teselación Voronoi restringido al perímetro de la manzana (`LOTIFICAR=1`) genera lotes congruentes con frente a calle, respetando las restricciones de integridad espacial y tipo de suelo.
- **Padrón de contribuyentes:** Genera personas físicas y morales con CURP y RFC válidos, copropiedades, cuentas de servicios y adeudos fiscales con distribución realista.

### 10.4 Escenarios con k6

| Escenario | Carga | Qué debe cumplirse |
| --- | --- | --- |
| Carga base | 200 usuarios virtuales, 30 min; 70 % mapa, 20 % consultas, 10 % trámites | Todos los objetivos de 10.2 |
| Estrés hasta romper | +50 usuarios cada 2 min hasta que p95 o errores fallen | Conocer el punto de quiebre y que el sistema se recupere solo al bajar la carga |
| Pico | De 0 a 1 000 usuarios en 30 s (cierre de predial) | Sin caídas; errores < 2 % durante el pico |
| Resistencia | 60 % de la carga base durante 4 h | Memoria y conexiones estables, sin fugas |
| Ráfaga de webhooks | 500 webhooks por minuto, 20 % duplicados | Cero recibos duplicados; todos procesados |
| Pagos concurrentes | 2 cargos simultáneos sobre la misma orden, 1 000 veces | Exactamente un recibo por orden |
| Editores concurrentes | 50 editores trazando en la misma manzana | Cero traslapes aceptados |
| Barrido de teselas | Todo el municipio de z15 a z19 | Ninguna tesela > 500 KB ni > 1 s |

### 10.5 Herramientas y entorno

- k6 para escenarios, con resultados enviados a Prometheus y tablero en Grafana.
- `pg_stat_statements` y `auto_explain` para encontrar consultas lentas; `tokio-console` para tareas bloqueadas en la API.
- El stub de proveedores (9.3) imita latencias del sandbox: 300 ms para Openpay, 800 ms para verificación de identidad.
- Corridas en un entorno fijo y documentado (CPU, RAM, versión de cada imagen) para que los resultados sean comparables entre semanas.

### 10.6 Cuándo se corre

- Carga base en cada merge a `main`, versión corta de 5 minutos.
- Todos los escenarios antes de cada entrega parcial y antes de la demo final.

## 11. Guidelines de desarrollo

Un solo repositorio, CI que bloquea el merge si algo falla y reglas cortas que los 7 pueden recordar. Lo que no está aquí se decide en el PR y se agrega a esta sección.

### 11.1 Estructura del repositorio

```
catastro/
├── apps/web/              SPA React + TS
├── crates/
│   ├── api/               Axum: rutas, handlers, servicios, repos, worker
│   ├── core/              catastro-core: clave, CURP/RFC, valuación, vigencias
│   └── datagen/           generador de datos sintéticos
├── db/migrations/         sqlx migrate, solo hacia adelante
├── tests/k6/              escenarios de carga
├── tests/fixtures/        respuestas grabadas de sandboxes
└── docker-compose.yml     postgis, martin, api (archivos en R2, correo con Resend)
```

### 11.2 Backend (Rust)

- Capas: ruta → handler → servicio de dominio → repositorio. Los handlers no tocan SQL; los repositorios no conocen HTTP.
- Consultas con `sqlx::query!` verificadas en compilación; `cargo sqlx prepare` en CI.
- Dinero con `rust_decimal`, nunca `f64`. Fechas legales en `America/Mexico_City`; todo lo demás en UTC.
- Errores de dominio con `thiserror`, respondidos como `application/problem+json` (RFC 9457). Sin `unwrap()` fuera de pruebas.
- `rustfmt` y `clippy -D warnings` obligatorios.
- Encabezado `Idempotency-Key` obligatorio en `POST /pagos` y en cualquier endpoint que cobre o emita.

### 11.3 API

- REST bajo `/api/v1`, recursos en español y plural (`/predios`, `/tramites/{folio}`).
- OpenAPI generado con `utoipa`; el cliente de TypeScript se genera de ese archivo, nunca se escribe a mano.
- Paginación por cursor; filtros como query params.
- Cada endpoint declara su permiso (`#[requiere("tramite:emitir:todos")]`) y su prueba de autorización por rol.

### 11.4 Frontend

- TypeScript en modo `strict`, ESLint y Prettier.
- Estado del servidor solo en TanStack Query; nada de copiarlo a un store global.
- La validación del cliente es solo de experiencia de usuario; la regla real vive en la API.
- Textos en español de México, centralizados para revisar ortografía en un solo lugar.

### 11.5 Git Flow y CI

- **Git Flow (ADR-0003):** La rama `main` solo recibe `release/X.Y.Z` y `hotfix/X.Y.Z` mediante merge commit y etiqueta `vX.Y.Z`, con back-merge a `develop`. El trabajo diario sale de `develop` y vuelve a `develop` por Pull Request con «Rebase and merge». Nunca push directo a `main` ni a `develop`.
- Ramas temáticas con prefijo según alcance: `feature/RF-PAG-03-spei`, `feature/RF-MAP-02-zoom` o `bugfix/<tema>`. La rama se borra al fusionarse.
- **Conventional Commits** con descripción imperativa en español (`feat(pagos): agrega cargo SPEI`, `feat(visor): agrega visor catastral municipal`).
- **CI:** Formato (`cargo fmt --check`), linter (`cargo clippy -D warnings`), pruebas con PostGIS en contenedor (`cargo test`), lint y build del frontend (`bun run build`), validación de OpenAPI sincronizado (`make check`) y escenarios de humo de k6.

### 11.6 Definición de terminado

- [x] El RF tiene pruebas unitarias y una prueba de autorización por cada rol que lo usa
- [x] Si toca una integración, la prueba de contrato contra el sandbox pasa
- [x] Si toca datos, la migración corre limpia desde cero
- [x] El endpoint aparece en OpenAPI y el cliente TS se regeneró
- [x] La bitácora registra el cambio cuando el RF lo exige

## 12. Riesgos y pendientes

El riesgo más grande no es técnico sino de equipo: Rust en el backend para 7 personas. El segundo es depender de proveedores de identidad que pueden pedir alta como empresa antes de dar acceso al sandbox.

### 12.1 Riesgos

| Riesgo | Impacto | Mitigación |
| --- | --- | --- |
| Curva de aprendizaje de Rust/Axum en el equipo | Retraso en el backend | Dos personas fijas en el núcleo de la API; el resto entra por módulos con plantillas de handler, servicio y repo |
| Proveedores de identidad piden registro de empresa para el sandbox | Sin validación automática de CURP o INE | Pedir acceso la primera semana a dos proveedores; mientras tanto, validación estructural local + revisión manual |
| Reglas espaciales sin probar en PostGIS real | Traslapes o rechazos falsos | Primera tarea del sprint 1: `docker compose up` y suite de pruebas espaciales |
| Acta de nacimiento sin sandbox | No hay validación automática completa | CURP del acta contra RENAPO + revisión manual |
| Pruebas de carga golpeando sandboxes | Bloqueo de cuentas | Stub de proveedores en todas las pruebas de carga (9.3) |
| Plan gratuito de MapTiler insuficiente | Mapa satelital sin servicio en la demo | Caché de teselas raster y monitoreo del consumo |

### 12.2 Supuestos y temas resueltos

- [x] Zona catastral de Coatzacoalcos: `01` urbana y `02` rural; clave de localidad `0001` (Cabecera).
- [x] Longitudes exactas de cada componente de la clave de 22 dígitos implementadas en `catastro-core`.
- [x] Algoritmo del dígito verificador Módulo 10 probado con suite de pruebas unitarias.
- [x] Catálogos de estado de conservación, terminación de obra y tipologías de construcción vigentes.
- [x] Formato de cédula catastral DGCV-015 y recibos oficiales con firma Ed25519 y QR verificable.
- [x] Roles y organigrama: Director autoriza trámites y firma digitalmente; personal opera con 2FA TOTP.
- [x] Tarifas vigentes en MXN registradas con rango de fechas (`daterange`).
- [x] Visor cartográfico municipal con búsqueda y ficha predial para Director y Personal.

### 12.3 Pendientes del equipo

- [x] Aprobar esta ERS (fuente de verdad oficial del proyecto)
- [x] Configuración de sandboxes reales: Openpay, Resend y Cloudflare R2
- [x] Implementación completa de Fases 0 a 9 de PLAN.md
- [ ] Fase 10: Ejecución de escenarios de estrés masivo con k6 y cierre final del proyecto

### Fuentes

- [Openpay · Referencia de la API](https://site.openpay.mx/en/docs/api) (sandbox, estados de cargo, 3D Secure, eventos de webhook y autenticación básica)
- [Openpay · Pruebas en sandbox](https://documents.openpay.mx/en/docs/testing.html)
- [Twilio · Test credentials](https://www.twilio.com/docs/iam/test-credentials)
- [Verifik · Validación de INE](https://docs.verifik.co/identity/mexico-ine/)
- [Incode · Validación de INE](https://developer.incode.com/api-reference/api-validate-ine/)
- [Argos · CURP Verifier](https://developers.argosidentity.com/es/verify/curp_verifier/overview)
- [Didit · Verificación de CURP](https://didit.me/pt-BR/blog/mexico-curp-database-validation/)
- [MapTiler Cloud · Términos del plan gratuito](https://www.maptiler.com/cloud/terms/)
- [Martin · servidor de teselas de MapLibre](https://github.com/maplibre/martin)
- [maplibre-gl-terradraw · FOSS4G 2025](https://talks.osgeo.org/foss4g-2025/talk/FJYFLZ/)

## 13. Extensiones: recibos por vivienda, documentos firmados y plantillas SND

> RF-41, RF-42 y §13.3 se retiraron el 1 dic 2026 (RF-RET-01, migración 0033): solo queda el predial (RF-40). Los datos de luz y agua se conservan sin pantalla ni escritura.

Esta sección agrega lo que faltaba al alcance original. El modelo de datos vive en la migración `db/002_servicios_firmas.sql`, ya validada contra el esquema base.

### 13.1 Requerimientos funcionales nuevos

| ID | Requerimiento | Actor |
| --- | --- | --- |
| RF-40 | Al seleccionar una vivienda o lote (en el mapa o en el selector), el ciudadano consulta el historial de sus recibos del predial por año, desde que adquirió el predio, y lo descarga en CSV. Lo que no pagó y prescribió (RF-PAG-09) se muestra como «Prescrito». | Ciudadano |
| RF-41 | Retirado. El ciudadano vincula un contrato de servicio (RPU de CFE, cuenta de CMAS) a un predio suyo y puede subir el PDF de un recibo. | Ciudadano |
| RF-42 | Retirado. Ventanilla captura recibos y carga archivos de convenio por lote; cada recibo registra su origen. | Ventanilla |
| RF-43 | Todo documento emitido (cédula, no adeudo, recibo oficial, orden de pago) se firma con Ed25519 sobre una carga canónica y lleva un QR verificable. El Administrador genera la llave de cada Director desde su cuenta en Usuarios; sin ella, el Director no puede firmar (#703). | Sistema |
| RF-44 | Cada documento tiene vigencia según su tipo: cédula 90 días, no adeudo 60 días, orden de pago con fecha límite obligatoria; recibo y acuse sin vencimiento. Emitir uno nuevo sustituye al vigente anterior. | Sistema |
| RF-45 | El verificador público muestra el estado efectivo (vigente, vencido, sustituido, cancelado) y registra cada consulta con la IP anonimizada. | Público |
| RF-46 | Inicio de sesión según la plantilla SND «Medios de autenticación»: correo y contraseña, y como segundo factor el código de la app autenticadora (TOTP) o un código de recuperación; Llave MX como opción futura. La e.firma ya no es medio para iniciar sesión (#1137). | Todos |
| RF-47 | La revisión de ventanilla sigue la plantilla SND de back office: barra de etapas, datos en rejilla, documentos con «Ver archivo», pregunta «¿La información es correcta?» y Volver / Siguiente. | Ventanilla |

### 13.2 Modelo de datos (migración 002)

- **Servicios.** `catalogo.proveedor_servicio`, `padron.contrato_servicio` (sin traslapes de vigencia por proveedor y cuenta) y `padron.recibo_servicio` (un recibo por contrato y periodo). La vista `padron.v_recibos_predio` une recibos de servicios con el historial predial; usa `security_invoker`, así que respeta RLS.
- **Firmas.** `seguridad.llave_firma` guarda solo la clave pública, su huella, titular y vigencia. La clave privada vive en KMS/HSM y nunca entra a la BD.
- **Documentos.** `tramites.documento_emitido` guarda UUID público, folio, SHA-256 del PDF, carga firmada, firma, llave, firmante, vigencia y sustitución. Triggers validan que la llave esté vigente y sin revocar, que el firmante sea su titular y que solo el Director firme cédulas y constancias; la constancia que sale sola (#1068) usa la llave del sistema, que está a nombre de un Director (`FIRMA_TITULAR`). El registro es inmutable una vez emitido.
- **QR.** `https://[DOMINIO]/v/<uuid>?s=<firma>`. El verificador recalcula la firma con la clave pública; no depende de la BD para probar autenticidad.

### 13.3 Integración con CFE y CMAS

Ninguno ofrece API pública ni sandbox. Los recibos entran por cuatro vías: archivo de convenio, carga del ciudadano, captura en ventanilla o un proveedor simulado para pruebas. El campo `origen` queda en cada recibo y se muestra en pantalla. El pago de luz y agua se hace en los canales del proveedor; solo el predial se cobra por Openpay.

### 13.4 Guías de interfaz

El portal externo ofrece «¿Te ayudo?» en todas sus pantallas; el asistente solo aparece al pulsarlo, no en la portada (cambio del 13 dic 2026, #955). El asistente usa opciones predefinidas de las fichas y la Ayuda, sin texto libre ni generación de respuestas. Permite regresar y reiniciar con teclado o pantalla táctil. Las fichas y el verificador son públicos. Para tramitar, orienta a crear la cuenta (o entrar, y regresar a lo elegido), validar la identidad o abrir el servicio según RF-CTA-16. Cada respuesta lleva a la acción exacta, no a la pestaña general: vincular, dar de alta o cambiar el propietario abren su diálogo en «Mis predios» (`?accion=`); un trámite del predio queda elegido si la persona tiene un solo predio; el pago lleva a «Mis recibos» y «¿Cómo va mi trámite?» al expediente si solo hay uno abierto (#955). Solo «Mi caso es otro» ofrece orientación personal, con teléfono y horario si el canal de mensajes no está disponible. Se aplica la [guía de redacción ciudadana](../redaccion-ciudadana.md).

- **Chips de estado con ancho fijo:** 168 × 26 px, o 112 × 22 px en la variante chica; texto centrado y recortado con elipsis. Todos los estados miden lo mismo.
- **Formularios sin saltos:** cada campo reserva su fila de ayuda o error (mínimo 19 px). El error cambia el color del borde con una sombra interior, sin cambiar el grosor. Mostrar u ocultar un error no mueve el diseño (medido: 0 px).
- En los formularios de captura y confirmación, Enter en un campo deja el formulario abierto. El envío se activa con un clic en el botón principal o con Enter o Espacio cuando ese botón tiene el foco. En las áreas de texto, Enter inserta un salto de línea. Los filtros de búsqueda se pueden aplicar con Enter.
- Al usar el enlace de regreso, se vuelve a la pantalla anterior del sistema con la misma posición de desplazamiento, filtros y página del listado. Si se abrió la pantalla por un enlace directo, se navega al destino de regreso que indica el enlace.
- Los accesos, secciones y acciones disponibles se muestran según los permisos efectivos de la sesión (RF-ROL-01). Si una acción permitida depende del estado del trámite, puede aparecer deshabilitada con la indicación de qué falta para usarla.

## 14. Roles y flujos de los BPMN

Aprobado el 28 nov 2026 (ADR-0006) y corregido el 1 dic 2026 (ADR-0007). Entre paréntesis o en su columna va el diagrama de origen. **Esta sección manda sobre las anteriores donde se contradigan**, pero cada regla entra en vigor al cerrar su fase de `PLAN.md`; mientras tanto el sistema sigue como dicen las secciones 4 a 8.

### 14.1 Roles

| Clave | Rol | Qué hace | Viene de |
| --- | --- | --- | --- |
| CIU | Ciudadano | Persona física: sus predios, trámites y pagos | CIU |
| MOR | Persona moral / notaría | Sus predios, los que el dueño autoriza y los de sus instrumentos | NOT y las cuentas CIU de persona moral |
| GES | Gestor de casos | Atiende casos, revisa documentos, traza, propone cobros, captura cédulas, valida personas morales, propone resolver discrepancias y cancelar recibos | VEN y EDI |
| DIR | Director | Autoriza planos, altas, precios, baja, fusión, subdivisión, cambio de propietario, zonas y valores; firma cédulas y constancias; resuelve controversias; decide discrepancias y cancelaciones; consulta estadísticas | DIR y AUT |
| ADM | Administrador | Usuarios, roles, catálogos, trabajos y bitácora; ve todos los trámites y casos y los asigna o reasigna con motivo, y ve el mapa del personal (ADR-0011) | ADM |

Las cuentas se convierten sin perder historial. Las de ANA se desactivan; el Administrador puede darles otro rol. Los roles personalizados cambian de base igual: VEN y EDI a GES; los de base ANA se desactivan.

| Permiso | CIU | MOR | GES | DIR | ADM |
| --- | --- | --- | --- | --- | --- |
| Ver predios en mapa | Propios | Propios, autorizados e instrumento | ✔ | ✔ | ✔ |
| Solicitar trámites | Propios | Propios, autorizados e instrumento | A nombre de | — | — |
| Pagar en línea | ✔ | ✔ | — | — | — |
| Revisar documentos y tomar casos | — | — | ✔ | — | — |
| Ver la bandeja, todos los trámites y casos | — | — | ✔ | ✔ | ✔ |
| Ver el expediente completo, incluida la INE y sus consultas (solo leer) | — | — | ✔ | ✔ | ✔ |
| Asignar o reasignar casos a un Gestor, con motivo | — | — | — | ✔ | ✔ |
| Validar personas morales y candidatos de vinculación | — | — | ✔ | — | — |
| Trazar | — | — | Con OT abierta | — | — |
| Proponer cobros | — | — | ✔ | — | — |
| Capturar cédula | — | — | ✔ | — | — |
| Autorizar plano, alta y precios | — | — | — | ✔ | — |
| Autorizar baja, fusión, subdivisión y cambio de propietario | — | — | — | ✔ | — |
| Firmar cédula y constancia | — | — | — | ✔ | — |
| Proponer zonas y valores | — | — | ✔ | — | — |
| Aprobar zonas y valores | — | — | — | ✔ | — |
| Resolver controversias | — | — | — | ✔ | — |
| Revisar pagos contra Openpay y proponer solución | — | — | ✔ | ✔ | — |
| Decidir discrepancias y autorizar cancelaciones de recibos | — | — | — | ✔ | — |
| Pedir la cancelación de un recibo | — | — | ✔ | — | — |
| Ver estadísticas y exportar | — | — | — | ✔ | — |
| Usuarios, roles, catálogos y trabajos | — | — | — | — | ✔ |
| Consultar bitácora | — | — | — | ✔ | ✔ |

**Separación de funciones** (en el dominio y en la base):

- Nadie autoriza lo que capturó, propuso o trazó.
- Nadie confirma un cobro a mano: lo hace Openpay. GES no autoriza, firma ni decide; DIR no traza ni captura.
- Ningún rol del personal recibe permisos de una cuenta sobre lo suyo (`…:propios` ni `…:instrumento`): pagar o vincular es del ciudadano y la persona moral.
- ADM no pide, firma ni autoriza trámites, ni recibe permisos de cédulas, movimientos, controversias, pagos, recibos, cobros, identidades ni valores. Ve todo para leer (trámites, expedientes con la INE y sus consultas, mapa y recibos) y reasigna casos; no valida identidades ni consulta la INE. El control es la bitácora (ADR-0011). GES no reasigna casos.

### 14.2 Requerimientos

| ID | Requerimiento | BPMN | Fase |
| --- | --- | --- | --- |
| RF-ROL-01 | Los cinco roles de 14.1 en permisos, RLS, `CHECK` y menús, con las cuentas convertidas | M1, M2 | 11 |
| RF-ROL-02 | Separación de funciones de 14.1, con pruebas por rol | M2 | 11 |
| RF-CTA-10 | Iniciar sesión y recuperar contraseña con correo, CURP o RFC; mismo mensaje si la cuenta no existe. Si dos cuentas en uso declaran la misma CURP o RFC, cada quien entra con su correo (#621). Recuperar una cuenta dada de baja manda el enlace para pedir que la reactiven (#680) | S1, S3 | 12 |
| RF-CTA-11 | Para recuperar la contraseña, además del enlace, código de 6 dígitos por correo en lugar del celular (3 envíos y 5 intentos por enlace). Restablecer la contraseña también confirma el correo (#622). Al registrarse basta el enlace: un código al mismo correo no prueba nada más. Sustituye la parte del celular de RF-CTA-04 y RF-CTA-07 | S2, S3 | 12 |
| RF-CTA-12 | Persona física y moral son cuentas separadas, cada una con su correo | S1 | 12 |
| RF-CTA-13 | Registrarse no consulta ni aparta nada del padrón: la cuenta nace con una persona provisional y se une a la suya cuando un Gestor valida los documentos de identidad que sube en el registro (la INE, RF-CTA-01) y en «Mi identidad» (RF-CTA-16). Con la INE del registro, la cuenta de persona física queda en revisión desde que se crea; la persona moral completa el acta, el poder y la constancia en «Mi identidad» (#966). Varias cuentas pueden declarar la misma CURP o RFC; la primera que lo prueba se queda con esa identidad, y desde entonces esa CURP ya no abre otra cuenta (RF-CTA-01); si su cuenta se da de baja, la identidad sigue siendo suya y se recupera al reactivarla (RF-CTA-14). Si solo está declarada, el registro sigue pero la pantalla lo señala y a la otra cuenta le llega un aviso (#606). «Mi identidad» muestra además los datos de la cuenta: nombre o razón social, CURP (la del representante en la persona moral), RFC, correo y celular con su estado de verificación, y al final la solicitud de baja (#914, #919) | S2 | 12 |
| RF-CTA-14 | El ciudadano o la persona moral no elimina su cuenta ni pide la baja desde el portal: no tiene botón para eso. La baja la da el Administrador desde Administración → Usuarios, con motivo (por ejemplo, si la persona lo pide en ventanilla): se cierran sus sesiones, su historial se conserva, queda en la bitácora y se puede reactivar (RF-ADM, #592). No libera correo, CURP ni RFC. Las solicitudes de baja que ya existían se siguen atendiendo desde la misma pantalla. (Cambio del 15 dic 2026, acuerdo del equipo: el ciudadano no debe tener acceso a ese botón. Antes solicitaba la baja con motivo y contraseña, #914, y antes aún eliminaba su cuenta, #837) | S1 | 12 |
| RF-CTA-15 | Al activar la app autenticadora (RF-CTA-08) se muestran una sola vez diez códigos de recuperación de un solo uso (`XXXX-XXXX`), para copiarlos o descargarlos. Con uno se entra sin la app; cuenta como intento para el bloqueo (RF-CTA-06) si falla, queda en la bitácora y le llega un correo al dueño. Con el segundo factor reciente se generan otros (los anteriores dejan de servir) o se quita la app propia para configurarla de nuevo; el aviso aparece con dos o menos. En la base solo hay huellas HMAC-SHA256 con llave del servidor, nunca el código. Así el único Administrador no se queda fuera si pierde su teléfono; reiniciar el TOTP de otra cuenta (RF-ADM) también borra sus códigos (#889) | — | 12 |
| RF-CTA-16 | Primero se valida la identidad y después se tramita: una cuenta ciudadana o de persona moral sin validar entra, ve el estado de su validación y sube o corrige sus documentos en «Mi identidad», pero no ve sus predios ni sus recibos, no inicia trámites ni vincula predios. En «Mis predios», «Mis trámites» y «Mis recibos» ve la pantalla «Antes valida tu identidad», con un enlace a «Mi identidad»; la API responde 403 a cualquier solicitud (cédula, constancia, alta, movimiento, cambio de propietario o pago de predial) antes de buscar el predio. En el inicio ve los pasos en orden: cuenta, correo, identidad (qué falta según su estado) y trámites, este bloqueado hasta validar (#913). «Verificar documento» sigue abierta para todos. Mientras no entregue sus documentos de identidad (la INE; la persona moral, los cuatro), al iniciar sesión llega a «Mi identidad» y cualquier otra página la regresa ahí (#958): solo usa «Mi identidad» (con la solicitud de baja), la verificación de un documento por su QR y las pantallas de acceso. No ve el menú, el buscador, los avisos, «¿Te ayudo?» ni los enlaces del pie de página; el encabezado deja el logotipo sin enlace, «Mi identidad» y su cuenta con «Cerrar sesión» (#973). Una cuenta cuenta como validada solo si un Gestor revisó sus documentos: las que se dieron por probadas antes con el folio de un recibo, un alta autorizada o la consulta de la CURP regresan a «sin enviar» y entregan su INE; los trámites que ya tenían abiertos se pueden terminar (#973). En «Identidades por validar» el Gestor ve al abrir las que esperan revisión y filtra por estado (por revisar, corrección pedida, rechazadas o todas) y tipo de persona, además de buscar por correo, CURP o RFC (#1089). Ya enviados, los documentos no se cambian mientras esperan revisión: «Mi identidad» vuelve a ofrecer subirlos solo cuando el Gestor pide corrección, y el Gestor no vuelve a pedirla hasta que la persona suba lo corregido (#1091). Observación de los revisores | P1, G6 | 12 |
| RF-CTA-17 | Desde «Mi identidad», cualquier cuenta con sesión (ciudadano, persona moral o personal) puede cambiar su celular de 10 dígitos sin contraseña y el número nuevo queda sin verificar. Para cambiar el correo se pide la contraseña actual (RF-CTA-06) y se conserva el anterior hasta confirmar una dirección disponible con el último enlace de un solo uso (24 h), momento en que se verifica el nuevo, se anulan los demás enlaces, se cierran todas las sesiones y se avisa a ambas direcciones, con la nueva enmascarada en el aviso a la anterior. | — | 12 |
| RF-VIN-05 | Los predios se sugieren por CURP o RFC y se vinculan con el folio; las coincidencias solo por nombre (mismo nombre del dueño en el padrón, otra CURP o RFC, con el folio del último recibo) las decide un Gestor, que aprueba o rechaza con motivo. Al vincular, la CURP o el RFC del ciudadano sale de su cuenta y no se edita; con la casilla «El predio está a mi nombre, pero con otra CURP o RFC», el mismo folio se manda a revisión del Gestor (#1066) | S2, G10 | 12 |
| RF-MOR-01 | Registro con acta constitutiva, identificación y poder del representante, y constancia del RFC | S2 | 12 |
| RF-MOR-02 | Sin validar, la persona moral entra, ve su estado y corrige documentos, pero no tramita ni ve predios (RF-CTA-16) | P1, G6 | 12 |
| RF-MOR-03 | Seguir un predio ajeno requiere que el dueño lo acepte desde su cuenta; antes no se muestra ningún dato. El dueño puede retirarlo | P2 | 12 |
| RF-MOR-04 | Registrar el predio de otra persona con instrumento público (notaría) o carta poder notariada. Solo persona moral o notaría | P3 | 13 |
| RF-MOR-05 | Cédula o constancia de un predio ajeno autorizado, con instrumento o carta poder. Solo persona moral o notaría | P4 | 13 |
| RF-CAS-01 | Bandeja: el Gestor toma casos libres (o se quedan con quien los empieza a trabajar) y, si no puede atender uno, pide soltarlo con motivo: lo sigue llevando hasta que el Director lo aprueba o lo rechaza (RF-CAS-06), así que el caso nunca queda sin Gestor (cambio del 12 dic 2026, #926); otro Gestor no los toca, salvo la revisión de documentos del expediente (RF-DOC-07), que no cambia al responsable. La bandeja dice quién lleva cada caso y cuántos días hábiles le quedan del plazo de 15, en alerta con 3 o menos. Tomar, pedir soltar y la decisión quedan en el historial del caso, que solo ve el personal (ADR-0010). La bandeja va por prioridad, calculada en el servidor y contada en días hábiles: urgente (cédula o constancia vencida o con 3 días o menos), alta (más de la mitad del plazo usado, un documento esperando revisión desde hace 2 días o más, o un movimiento sin plazo legal con 10 días o más) y normal; dentro de cada una, el que vence antes, o del más reciente al más viejo si se elige. Cada caso dice desde cuándo se solicitó, cuántos días lleva y cuánto espera su documento, y los urgentes le llegan al Gestor que los lleva en la campana (cambio del 12 dic 2026, #927). La campana del personal avisa de lo que hay que atender: al Gestor, sus asignaciones, los trámites nuevos, las correcciones que reenvió el solicitante (haya o no un documento por revisar), el pago confirmado, la devolución del Director con su motivo, la decisión sobre los cobros que propuso, las oposiciones y el final del trámite (este último llega ya leído); al Director, los trámites que esperan su firma y los cobros por autorizar. Cuenta solo lo no leído: abrir el trámite marca sus avisos como leídos para esa persona. Se actualiza sola cada 15 s, también en segundo plano (cambio del 15 dic 2026, #1037, #1051, #1093). La campana, del personal y del ciudadano, separa «Sin leer» (arriba) de «Leídas»; cada aviso de un trámite se marca como leído o no leído sin abrirlo, y «Marcar todas como leídas» las marca juntas. Lo leído se guarda en la base por persona y trámite, también el del ciudadano, que antes vivía en su navegador: se ve igual en cualquier dispositivo. Al ciudadano su aviso depende del estado del trámite, así que vuelve a contar si el trámite cambia de estado (cambio del 16 dic 2026, #1117) | G1 | 13 |
| RF-CAS-02 | El Gestor pide un documento con su motivo: entra como obligatorio al expediente, el trámite pasa a observaciones y se avisa por correo | G2, S6 | 13 |
| RF-CAS-03 | La visita se programa en días hábiles de 8:00 a 15:00, hasta 90 días a partir de hoy. Se admite una fecha pasada o de hoy desde el primer paso a «pagado» en alta, fusión y subdivisión, o a «en revisión» en los demás trámites. Si falta ese evento, se usa la fecha de solicitud. El solicitante ve la fecha y recibe correo de programación solo si es futura. Mientras no tenga resultado, la visita se puede mover incluso si ya pasó. El resultado se registra desde la hora programada. Las visitas se ordenan por su fecha, no por cuándo se capturaron. Si no procede, se avisa al solicitante y el trámite no cambia de estado, pero no va al Director hasta que otra visita con fecha posterior proceda; programar otra visita no basta. Una cédula ya pagada puede llevar otra visita | G2, G4 | 13 |
| RF-CAS-04 | Toda autorización puede devolver con motivo para corregir o rechazar en definitiva con motivo | S7, C2, C4, C5 | 13 |
| RF-CAS-05 | Reparto: un caso que llega a revisión o a pagado se asigna solo, en ese momento, al Gestor activo que menos casos ha recibido en el mes (repartos, tomas y reasignaciones; el mismo trámite cuenta una vez), para no castigar al que termina rápido; en empate, al que lleva más tiempo sin recibir uno. Nunca a quien pidió el trámite, ni de regreso a quien lo acaba de soltar o devolver si hay otro disponible. Si no hay ningún Gestor disponible, se avisa por correo al Director y al Administrador (una vez al día) y se reintenta cada hora (cambio del 12 dic 2026, #917). Cada toma, suelta, reparto y reasignación queda en el historial del caso (ADR-0010) | G1 | 13 |
| RF-CAS-06 | El Director o el Administrador asigna un caso libre o reasigna uno abierto a otro Gestor activo, con motivo, viendo cuántos casos lleva cada uno; cada asignación queda en el historial del caso y en la bitácora. También decide las solicitudes de los Gestores para soltar un caso (las ve en su tablero y en la campana): las aprueba eligiendo a otro Gestor activo, o dejando que el sistema elija con la regla de RF-CAS-05, y el caso pasa en ese momento; o las rechaza con motivo y el caso sigue con el mismo Gestor, que recibe el aviso (cambio del 12 dic 2026, #926). Si el Administrador bloquea, da de baja o cambia de rol a un Gestor, sus casos abiertos vuelven al reparto (la liberación no reinicia el día hábil de espera) (ADR-0010, ADR-0011) | G1, M2 | 13 |
| RF-CAS-07 | Hablar con un Gestor: el ciudadano o la persona moral con la identidad probada escribe su duda y la atiende una persona. Solo se ofrece desde el asistente («¿Te ayudo?» → «Mi caso es otro») y solo sobre un trámite propio con expediente, ya enviado y que pasó por revisión (de `en_revision` en adelante, sin terminar); el pago del predial no cuenta porque no se revisa. Si tiene varios, elige cuál. No es una pestaña del encabezado ni un botón del expediente, y ya no hay consultas generales (las que existían se siguen leyendo). La API rechaza la consulta sin trámite (422) o con el trámite en `recibido`, sin haber pasado por `en_revision` o del predial (409). La consulta la atiende el Gestor que lleva el caso (si cambia de Gestor, se va con él); si el caso aún no tiene Gestor, se reparte en el momento al Gestor que menos consultas ha recibido en el mes y, si no hay ninguno, la toma el primero que conteste. Es una guía, no un trámite: arriba se pide no escribir datos personales. Por turnos (el ciudadano no escribe dos veces seguidas), hasta 5 mensajes del ciudadano por consulta y una abierta por trámite. El Gestor puede enlazar una pantalla del portal, contesta en 2 días hábiles (pasado eso, la consulta sale atrasada) y la cierra con nota opcional; se cierra sola al terminar el trámite. Avisos: al Gestor en la campana y por correo; al ciudadano, por correo y sin el contenido. RLS: el ciudadano ve las suyas; el Gestor, las que atiende y las libres; el Director y el Administrador, todas, solo para leer. Cada mensaje queda en la bitácora (cambio del 12 dic 2026, #923; solo desde el asistente y con el trámite en revisión desde el 13 dic 2026, #956) | G1, M2 | 13 |
| RF-COB-01 | El Gestor propone cobros por concepto y el Director los aprueba, devuelve o rechaza; sin aprobar no se pueden pagar. En cada concepto el Gestor escribe el importe en pesos (mayor que $0, hasta $999,999.99, con centavos), con la tarifa del catálogo como referencia y un botón «Sugerir precio» que lo llena con lo que calcula el sistema (en el alta, por la superficie declarada); lo puede cambiar. Lo que se cobra por bloque de superficie («cada 100 m² adicionales») se sigue proponiendo con la cantidad de bloques. La API valida el importe y el Director lo revisa al autorizar (ADR-0007) (cambio del 16 dic 2026, #1119) | D6 | 13 |
| RF-MOV-08 | Alta: DIR autoriza los precios, se paga, GES programa la visita, visita y traza, y DIR autoriza el plano; ahí se activa con clave. Se traza con lo visto en campo: sin una visita registrada y procedente no se puede trazar (409) ni el plano va al Director; el alta de oficio (RF-MOV-10) no lleva visita. Si es exento, sin cobro. Si mide más, se cobra la diferencia antes de autorizar | C4, G2, D5, D6 | 13 |
| RF-MOV-09 | Oposición al cambio de propietario: 15 días hábiles | C6, G5 | 13 |
| RF-MOV-11 | Cambio de propietario por compra o donación, herencia o sentencia: no bloquea el predio ni muestra datos hasta que GES valida el documento; DIR autoriza por porcentajes y quien ya no es dueño pierde el acceso. Nadie se transmite a sí mismo (#641). Herencia entre varios (#1064): cada heredero pide su parte, sobre el predio completo, en su propio trámite y desde su cuenta; las herencias parciales de la misma persona avanzan a la vez, sin pasar entre todas de lo que tiene quien transmite, y el predio queda en copropiedad. Si una está en controversia, las demás esperan a que se resuelva. La compra, la sentencia y la herencia del predio completo van de una en una. Partir el terreno es una subdivisión. Con predial pendiente (no prescrito) no se aprueba: GES rechaza el documento con ese motivo y el trámite pasa a observaciones (#701). Al solicitar solo se avisa la regla, sin decir si ese predio debe | C6, G5, D1, D4 | 13 |
| RF-MOV-10 | GES abre el alta de un bien municipal, ejido o institución con su documento y la traza; DIR autoriza; sin cobro | G11 | 13 |
| RF-TRA-10 | La constancia se emite con firma electrónica y QR: ya pagada y sin adeudo sale sola con la llave del sistema; exenta, regresada o con adeudo al pagar, la firma el Director (#1068) | C3 | 13 |
| RF-TRA-12 | El solicitante acepta la constancia con un código de 6 dígitos de su correo (3 envíos, 5 intentos, 30 minutos); sin aceptar no pasa a revisión | C3 | 13 |
| RF-TRA-13 | La baja lleva causa (duplicado, error de registro, vía pública o sentencia) y el cambio de propietario pide el documento de su motivo | C5, C6 | 13 |
| RF-PAG-09 | Pagar el predial en línea por periodos desde la adquisición; el rol interno solo consulta. Prescripción: del predial sin pagar solo se cobran los últimos 5 años, los 30 bimestres más recientes contando el actual, de hoy hacia atrás; lo anterior prescribe, no cuenta como adeudo ni detiene trámites, y se conserva en el historial (decisión de Pako, 6 dic 2026). Los predios que nacen de un alta, una fusión o una subdivisión reciben su predial al autorizarse, en la misma transacción: por bimestre, 0.025 % del valor del suelo con mínimo de $120, igual que el resto del padrón; los exentos no reciben (#1158, #1168) | S9 | 14 |
| RF-PAG-10 | Todo pago (tarjeta, SPEI o tienda) lo confirma Openpay y el recibo sale solo. Sin cuenta, GES imprime la orden con su referencia | S5 | 14 |
| RF-PAG-11 | GES pide cancelar un recibo y DIR decide; cancelarlo cancela el documento ligado y el QR lo muestra | G13 | 14 |
| RF-EDI-06 | Importar KML o CSV de vértices con vista previa de errores y traslapes; nada se guarda hasta confirmar | G3 | 15 |
| RF-TRA-11 | Captura de cédula: destino, avalúo, suelo, mérito, demérito y construcciones. El Gestor la envía a firma y el Director se la devuelve con motivo (§8.1) | G7, D2 | 15 |
| RF-VAL-01 | Zonas, manzanas, servicios y valores: GES propone y DIR aprueba; solo entonces se aplican, con vigencia e impacto mostrado. El valor de suelo se propone eligiendo en el mapa una colonia completa (también buscable en una lista) o una sola calle dentro de su colonia, que también se busca por su nombre (al tocar un tramo se aplican todos los tramos de esa calle en esa colonia); el impacto cuenta solo los predios afectados por ese alcance y la fecha de inicio debe ser posterior al último inicio ya aprobado para esa colonia o esa calle. El servicio se propone por colonia y la zona por región, ambos en el mapa o en la lista; el valor de construcción se propone por tipología, sin mapa. En la pantalla «Crear manzana nueva» de Zonas y valores, el Gestor dibuja o importa la manzana sin OT y puede elegir una región existente, ampliarla si la manzana queda a 1 km o menos o proponer una nueva, igual que en el trámite. Si el Director devuelve una propuesta de suelo, construcción, zona o servicio, el Gestor que la hizo la corrige con «Corregir y proponer de nuevo», que abre su formulario con lo que había propuesto y el motivo del Director, y la manda como una propuesta nueva; la devuelta queda en el historial (#1210) | G9, D3 | 15 |
| RF-RET-01 | Retirar recibos de luz y agua (RF-40 a RF-42, §13.3) y cambio de zona por predio (RF-MOV-07); los datos históricos se conservan | — | 16 |

Se quedan el folio del recibo predial (RF-VIN-02) y el verificador por QR (RF-ADM-03). No entran el chat (S6) ni la asesoría (C7): la comunicación es por observaciones y correo.

#### Alcance de los cobros del alta

- **Propuesta inicial (RF-COB-01).** En el alta no exenta se cotiza una unidad de plano catastral base. Los bloques adicionales se calculan con la superficie declarada y las tarifas vigentes del alta. Una fracción de bloque adicional cuenta como un bloque completo. Si el ciudadano no declaró la superficie, se sugiere y se propone solo el plano base; lo que falte se cobra como diferencia al medir (RF-MOV-08, #1139).
- **Cobro complementario (RF-MOV-08).** Si la superficie validada del trazo genera un importe mayor, se cobra la diferencia después de descontar lo previamente pagado. El Director autoriza el plano una vez pagada la diferencia.
- **Conceptos del alta.** La cédula catastral se solicita como trámite independiente (RF-TRA-01). El deslinde y el número oficial quedan fuera del cobro automático del alta porque el procedimiento carece de condiciones de aplicación y tarifas configuradas para esos conceptos.

### 14.3 Cambios en los estados

- **Predial:** `recibido` → `por_pagar` → `pagado` → `emitido`, sin expediente. Se abona todo o nada; si algún bimestre cambió, el cargo queda como discrepancia por devolver.
- **Trámite de alta:** `en_revision` → `por_autorizar` (precios) → `por_pagar` → `pagado` (visita y trazo) → `por_autorizar` (plano) → `emitido`. Pasa de `pagado` a `por_autorizar` cuando el Gestor envía el trazo, y si el Director lo regresa vuelve a `pagado`; la fusión y la subdivisión, igual (#702). Si es exento, `en_revision` → `pagado` sin cobro. Quien lo abrió lo cancela mientras el trazo no esté con el Director, que al autorizar aprueba también el documento. Si la orden expira, el predio sigue `en_tramite` e invisible para otros.
- **Cualquier trámite:** `por_autorizar` → `observaciones` (devuelto) o `rechazado` (definitivo); los dos exigen motivo. La cédula, en vez de `observaciones`, vuelve al Gestor.
- **Cédula (G7, D2):** `pagado` (o `en_revision` si es exenta) es la captura del Gestor. Pasa a `por_autorizar` cuando el Gestor la envía a firma, y vuelve con el Gestor si el Director se la devuelve. Antes pasaba sola a firma al pagarse y se firmaba aunque nadie la hubiera capturado.
- **Ya pagado y corregido:** al aprobarse otra vez el expediente, `en_revision` → `por_autorizar`, sin otra orden de pago.
- **Orden de pago:** se agrega `por_autorizar` → `pendiente` cuando DIR aprueba.
- **Predio:** `en_tramite` → `activo` al autorizar el plano; si el alta no procede, `en_tramite` → `baja`. En la subdivisión, los lotes se activan al autorizarla el Director.

### 14.4 Errores de los diagramas que no se implementan

La flecha suelta «No hace falta visita» de C4 (desde #1054 el alta siempre lleva visita, y la pregunta salió de G2), la subdivisión que cae en la fusión en G8, el cambio de propietario que pasa a trazar lotes en C8 y el registro que se repite al corregir en S2. C6 y G5 no existen en el archivo.
