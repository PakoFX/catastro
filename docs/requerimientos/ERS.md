# ERS · Sistema de Catastro Municipal de Coatzacoalcos

Nov 12, 2026 · @Daniel

## 1. Introducción

El sistema será una SPA en React + TypeScript con MapLibre, una API en Rust con Axum y PostgreSQL con PostGIS. Los pagos van con Openpay y cada integración externa se prueba contra un sandbox real, sin mocks hechos en casa. Este documento es la referencia que el equipo aprueba antes de escribir código.

### 1.1 Alcance

- Un solo municipio: Coatzacoalcos, Veracruz (clave 040), con datos ficticios y reglas reales de la Ley de Catastro del Estado.
- Trámites que se automatizan de punta a punta: cédula catastral y constancia de no adeudo.
- Movimientos catastrales con flujo de autorización: alta, cambio de propietario, fusión, subdivisión y baja.
- Mapa plano y satelital (sin 3D), editor cartográfico y estadísticas de servicios por calle.
- Fuera de alcance: cobro en producción, firma electrónica avanzada (e.firma del SAT) y los requerimientos no funcionales del PDF original, que esta ERS sustituye.

### 1.2 Decisiones tomadas

| Tema | Decisión | Estado |
| --- | --- | --- |
| Pasarela de pago | Openpay (BBVA), tarjeta, SPEI y efectivo en tienda (Paynet), en sandbox | Acordado |
| Mapa | MapLibre GL JS + teselas vectoriales desde PostGIS | Acordado |
| API | Rust + Axum | Acordado |
| Base de datos | PostgreSQL 17 + PostGIS 3.5 | Acordado |
| Frontend | React + TypeScript + Vite; sin WASM en el MVP (ver 3.2) | Propuesta |
| Integraciones | Todas contra sandbox real del proveedor | Acordado |

### 1.3 Definiciones

| Término | Significado |
| --- | --- |
| Predio | Terreno registrado con clave catastral y polígono |
| Manzana | Agrupación de predios dentro de una región catastral |
| Región catastral | Zona homogénea de unas 150 manzanas |
| Clave catastral | 22 dígitos: zona, municipio, localidad, región, manzana, lote, nivel, departamento y dígito verificador |
| OT | Orden de trabajo; habilita al editor a modificar un predio |
| Línea de captura | Referencia de pago con fecha límite |
| MVT | Mapbox Vector Tile, formato binario de teselas que pinta MapLibre |
| SRID 4326 / 32615 | WGS84 para guardar; UTM zona 15N para medir áreas |

### 1.4 Referencias

- *Sistema de Catastro Municipal de Coatzacoalcos: descripción del proyecto* (10 nov 2026), requerimientos funcionales y modelo preliminar.
- Ley de Catastro del Estado de Veracruz y su Reglamento (Gaceta Oficial núm. 227, 2006), Arts. 5, 6 y 24.

## 2. Arquitectura

Un monolito modular en Rust concentra reglas, permisos y llamadas a proveedores; PostgreSQL con PostGIS es la única fuente de verdad. Solo las capas públicas del mapa (regiones, colonias, calles) se sirven sin pasar por la API.

&#91;embedded content: arquitectura · 7 componentes, 3 sandboxes\]

El navegador habla con Openpay solo para tokenizar la tarjeta y con MapTiler para el mapa base; todo lo demás entra por Caddy hacia la API. La API y el worker comparten binario y base de datos, así que no hay broker de mensajes que operar.

## 3. Stack tecnológico

El rendimiento del mapa depende de cuántos datos viajan al navegador, no del lenguaje del frontend. Por eso la apuesta es teselas vectoriales generadas en PostGIS y servidas por Rust, con un frontend en TypeScript.

### 3.1 Componentes

| Capa | Tecnología | Para qué |
| --- | --- | --- |
| SPA | React + TypeScript + Vite, TanStack Router y TanStack Query, Tailwind | Pantallas, formularios, caché de datos del servidor |
| Mapa | MapLibre GL JS + Terra Draw | Render WebGL de capas; trazo y edición de polígonos |
| API | Rust estable, Axum, Tokio, tower-http, sqlx, utoipa (OpenAPI) | Endpoints REST, RBAC, reglas de negocio |
| Teselas | `ST_AsMVT` desde la API para capas con permisos; [Martin](https://github.com/maplibre/martin) para capas públicas (regiones, colonias, calles) | Mandar al navegador solo lo visible en cada zoom |
| Datos | PostgreSQL 17 + PostGIS 3.5, `btree_gist`, `pgcrypto`, `citext` | Datos, geometrías, restricciones de no traslape |
| Trabajos en segundo plano | Worker en el mismo binario Rust, cola en Postgres con `FOR UPDATE SKIP LOCKED` | Vencimientos, conciliación de pagos, validación de documentos |
| Archivos | Cloudflare R2 (API compatible con S3), un bucket por ambiente (ADR-0001) | Expedientes, PDFs emitidos |
| PDF y QR | Typst embebido en Rust + crate `qrcode` | Cédula DGCV-015, constancia y recibo con QR |
| Observabilidad | `tracing` + OpenTelemetry, Prometheus, Grafana | Latencias, errores, consultas lentas |
| Pruebas de carga | k6 | Escenarios de estrés (sección 10) |
| Entorno | Docker Compose; Caddy como proxy inverso con HTTPS | Mismo entorno para los 7 integrantes |

### 3.2 ¿Y WASM?

No en el MVP. MapLibre ya pinta con WebGL y decodifica las teselas en Web Workers, así que un frontend en Rust/WASM no acelera el mapa: solo añade un puente Rust↔JS alrededor de una librería JavaScript.

Los cuellos de botella reales son tres, y cada uno tiene su solución fuera del frontend:

1. Volumen de geometrías: teselas vectoriales por zoom en lugar de GeoJSON completo.
2. Consultas espaciales: índices GiST y geometría simplificada por zoom en PostGIS.
3. Listas largas en el panel de capas: virtualización de listas (TanStack Virtual) y paginación en la API.

WASM entra solo si el perfilado demuestra un cómputo pesado en el cliente, por ejemplo validar traslapes mientras el editor dibuja. En ese caso se compila a WASM el crate `catastro-core` y se usa desde un Web Worker.

### 3.3 Crate compartido `catastro-core`

Un crate de Rust sin dependencias de red ni de base de datos con la lógica que debe ser idéntica en todos lados: dígito verificador de la clave catastral, validación estructural de CURP y RFC, fórmula de valuación y reglas de vigencia. La API lo usa nativo; el frontend puede usarlo como WASM más adelante sin reescribir nada.

## 4. Roles y control de acceso (RBAC)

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
- El administrador no autoriza trámites: el rol ADM no tiene ningún permiso `tramite:*`.
- El cajero no puede cancelar un recibo que él mismo emitió sin justificación registrada.

### 4.3 Implementación

- Permisos como cadenas `recurso:acción:alcance` (por ejemplo `predio:leer:propios`), guardados en `rol_permiso`; agregar un permiso no requiere cambiar código de rutas.
- Cada request abre una transacción con `SET LOCAL app.usuario_id` y `app.rol`; las políticas RLS de `predio`, `tramite` y `documento` leen esas variables.
- Sesiones del lado del servidor en cookie `HttpOnly` + `SameSite=Strict`; expiración por inactividad.
- Segundo factor TOTP obligatorio para el personal y para acciones sensibles del ciudadano (cambio de correo, vinculación de predios, pagos).

## 5. Requerimientos funcionales

Son 58 requerimientos en 10 módulos, todos tomados del PDF del proyecto. La prioridad M (must) entra al MVP; S (should) entra si el calendario lo permite. Cada ID se usa como referencia en issues, ramas y pruebas.

### 5.1 Cuentas y acceso (CTA)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-CTA-01 | Registro de persona física (nombre, apellidos, CURP, RFC opcional, correo, celular) | M |
| RF-CTA-02 | Registro de persona moral (razón social, RFC de 12, representante con CURP) | M |
| RF-CTA-03 | Contraseña de al menos 12 caracteres, hash Argon2id | M |
| RF-CTA-04 | Verificación de correo con enlace de 24 h y de celular con código de 6 dígitos | M |
| RF-CTA-05 | Validación de CURP: estructura, dígito verificador, coherencia con fecha y sexo, y consulta a RENAPO vía proveedor | M |
| RF-CTA-06 | Bloqueo tras 5 intentos fallidos | M |
| RF-CTA-07 | Recuperación con enlace de un solo uso de 30 min + código por celular | M |
| RF-CTA-08 | Segundo factor TOTP para personal y acciones sensibles | M |
| RF-CTA-09 | Registro sin predios permitido | M |

### 5.2 Vinculación de predios (VIN)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-VIN-01 | Vincular por CURP o RFC del propietario, nunca solo por nombre | M |
| RF-VIN-02 | Pedir un dato que solo el dueño conoce (folio del último recibo predial) | M |
| RF-VIN-03 | Con varios predios, el ciudadano elige uno por trámite | M |
| RF-VIN-04 | Copropiedad: titular de mayor porción + «y copropietario(s)» | M |

### 5.3 Documentos y validación (DOC)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-DOC-01 | Expediente por trámite con requisitos según tipo de persona (catálogo `tipo_documento`) | M |
| RF-DOC-02 | Estados: Pendiente, Aprobado automático, En revisión manual, Rechazado, Vencido | M |
| RF-DOC-03 | Validación automática: lectura de QR, extracción de datos y consulta al proveedor | M |
| RF-DOC-04 | Lo que el sistema ya tiene (predial, cédula del año) se consulta, no se pide | M |
| RF-DOC-05 | Revisión manual de ventanilla con motivo de rechazo obligatorio | M |
| RF-DOC-06 | El titular del documento de propiedad debe coincidir con el titular del trámite | M |

### 5.4 Trámites (TRA)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-TRA-01 | Solicitar cédula catastral por predio | M |
| RF-TRA-02 | Solicitar constancia de no adeudo por predio | M |
| RF-TRA-03 | Folio y acuse de recibido con sello digital | M |
| RF-TRA-04 | Fecha límite a 15 días hábiles (calendario de inhábiles configurable) | M |
| RF-TRA-05 | Cédula generada en el orden exacto del formato DGCV-015 | M |
| RF-TRA-06 | Valuación: terreno = superficie × valor unitario × coeficientes; construcción = Σ área × valor por tipo × deméritos; sin valor autorizado = provisional | M |
| RF-TRA-07 | Cédula inmutable al emitirse; corregir = reexpedir y sustituir | M |
| RF-TRA-08 | Vigencia: cédula 90 días, no adeudo 60 días; aviso antes de descargar | M |
| RF-TRA-09 | Emisión solo con pago confirmado y expediente aprobado | M |

### 5.5 Pagos (PAG)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-PAG-01 | Orden de pago por trámite pagable, con monto desde `tarifa` vigente | M |
| RF-PAG-02 | Cobro con tarjeta (token de Openpay.js, nunca datos de tarjeta en el servidor) | M |
| RF-PAG-03 | Cobro por SPEI con CLABE de referencia | M |
| RF-PAG-04 | Cobro en efectivo en tienda (Paynet) con código de barras y fecha límite | M |
| RF-PAG-05 | Confirmación por webhook idempotente; nunca por el redirect del navegador | M |
| RF-PAG-06 | Recibo oficial con folio, conceptos, firma y QR | M |
| RF-PAG-07 | Conciliación diaria contra la API de Openpay y cancelación con justificación | M |
| RF-PAG-08 | Exentos (municipal, ejido, institución) no generan orden de pago | M |

### 5.6 Mapa (MAP)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-MAP-01 | Mapa base plano y satelital conmutables, sin 3D | M |
| RF-MAP-02 | Capas: regiones, colonias, calles, manzanas, predios y construcciones, con panel de capas | M |
| RF-MAP-03 | Al iniciar sesión se abre el mapa filtrado en el servidor según rol | M |
| RF-MAP-04 | Búsqueda por clave, propietario, calle y colonia; filtros por zona, uso y tipo | M |
| RF-MAP-05 | Botón Agregar predio que abre el trámite de alta | M |

### 5.7 Editor cartográfico (EDI)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-EDI-01 | Trazo por coordenadas y a mano, solo con OT abierta | M |
| RF-EDI-02 | Coordenadas en WGS84; áreas en UTM 15N | M |
| RF-EDI-03 | Sin traslapes entre predios y todo dentro del límite municipal | M |
| RF-EDI-04 | Trazo en borrador hasta autorización del Director y asignación de clave | M |
| RF-EDI-05 | Numeración de lotes en espiral horaria dentro de la manzana | S |

### 5.8 Movimientos catastrales (MOV)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-MOV-01 | Alta: documentos, validación de titular y de traslape, predio invisible para otros hasta autorización | M |
| RF-MOV-02 | Cambio de propietario con historial; oposición pasa a controversia | M |
| RF-MOV-03 | Fusión: colindantes, mismo propietario, predial al corriente; conserva la clave del lote menor | M |
| RF-MOV-04 | Subdivisión: clave por lote nuevo y suma de superficies igual a la del predio madre | M |
| RF-MOV-05 | Baja nunca con adeudo; nada se borra; cada movimiento genera ficha con causa | M |
| RF-MOV-06 | Bienes municipales, ejidos e instituciones solo los registra el Director | M |

### 5.9 Estadísticas (EST)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-EST-01 | Porcentaje de predios con cada servicio por colonia y por calle | M |
| RF-EST-02 | Ranking de calles con menos servicios y mapa temático | S |
| RF-EST-03 | Exportación a CSV y PDF | S |

### 5.10 Administración y bitácora (ADM)

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-ADM-01 | CRUD de usuarios, roles, catálogos y tarifas con vigencia | M |
| RF-ADM-02 | Bitácora de solo inserción con hash encadenado sobre cédulas, geometrías, pagos y roles | M |
| RF-ADM-03 | Verificador público por QR: vigente, vencido o cancelado | M |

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

La validación local se hizo sin PostGIS (no está instalado aquí), con tipos geométricos simulados. Las reglas espaciales deben probarse en el primer `docker compose up` con la imagen `postgis/postgis:17-3.5`.

### 6.5 Supuestos por confirmar

- Longitudes de localidad (4), lote (3), nivel (2) y departamento (2) dentro de la clave de 22; el PDF solo fija región (2) y manzana (3).
- Catálogos de E (estado de conservación) y T (terminación de obra): por ahora texto libre.
- Algoritmo del dígito verificador: vive en `catastro-core`, no en SQL, para poder cambiarlo sin migración.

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
    A-->>C: folio + acuse + lista de requisitos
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

## 8. Máquinas de estado

Cada estado es un `ENUM` en la base de datos y cada transición pasa por una sola función del dominio en Rust que valida el par (estado actual, evento) y escribe `tramite_evento`. Una transición que no aparece aquí es un error 409.

### 8.1 Trámite

```mermaid
stateDiagram-v2
    [*] --> recibido
    recibido --> en_revision : documentos completos
    en_revision --> observaciones : faltan o rechazados
    observaciones --> en_revision : ciudadano corrige
    en_revision --> por_pagar : expediente aprobado
    en_revision --> por_autorizar : exento
    por_pagar --> pagado : webhook confirmado
    por_pagar --> vencido : orden expirada
    pagado --> por_autorizar
    por_autorizar --> emitido : Director firma
    por_autorizar --> observaciones : Director regresa
    en_revision --> rechazado
    recibido --> cancelado : ciudadano cancela
    observaciones --> vencido : 15 días hábiles sin respuesta
    emitido --> [*]
    rechazado --> [*]
    vencido --> [*]
    cancelado --> [*]
```

Se agregaron dos estados al PDF: `por_pagar` (expediente listo, falta el pago) y `por_autorizar` (pagado o exento, falta la firma del Director). Sin ellos, "Pagado" mezclaba dos esperas distintas.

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
| CURP contra RENAPO | Proveedor de verificación (por elegir: [Didit](https://didit.me/pt-BR/blog/mexico-curp-database-validation/), [Argos](https://developers.argosidentity.com/es/verify/curp_verifier/overview)) | Didit incluye 500 verificaciones gratis al mes; Argos expone API con llave | Coincide, no coincide, CURP dada de baja, timeout |
| INE contra Lista Nominal | [Verifik](https://docs.verifik.co/identity/mexico-ine/) o [Incode](https://developer.incode.com/api-reference/api-validate-ine/) | Verifik publica *fixtures* de sandbox; Incode tiene ambiente demo | Vigente, no vigente, datos que no coinciden |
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

- **Ciudadano y notaría:** reciben sus pocos predios como GeoJSON en una sola respuesta; no necesitan teselas.
- **Roles que ven todo:** teselas MVT por zoom desde `cartografia.mvt_predios`, solo desde z15 y con geometría simplificada debajo de z17.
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

### 10.3 Datos sintéticos

Un generador en Rust llena la base con 150 000 predios y 300 000 construcciones dentro del límite municipal: divide cada manzana en lotes con `ST_SquareGrid` y `ST_VoronoiPolygons`, crea personas con CURP estructuralmente válidas y reparte historial predial con adeudos al 20 %. El volumen es un supuesto con holgura; se ajusta cuando el ingeniero confirme el tamaño real del padrón.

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

### 11.5 Git y CI

- Trunk-based: ramas cortas desde `main` con el ID del requerimiento, por ejemplo `feat/RF-PAG-03-spei`.
- Conventional Commits; PR con al menos una revisión y CI en verde.
- CI: formato, clippy, pruebas de Rust con PostGIS en contenedor, lint y build del front, smoke de k6 de 5 minutos.

### 11.6 Definición de terminado

- [ ] El RF tiene pruebas unitarias y una prueba de autorización por cada rol que lo usa
- [ ] Si toca una integración, la prueba de contrato contra el sandbox pasa
- [ ] Si toca datos, la migración corre limpia desde cero
- [ ] El endpoint aparece en OpenAPI y el cliente TS se regeneró
- [ ] La bitácora registra el cambio cuando el RF lo exige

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

### 12.2 Pendientes con el ingeniero

- [ ] Zona catastral de Coatzacoalcos (01 a 15) y catálogo de localidades
- [ ] Longitudes exactas de cada componente de la clave de 22 dígitos
- [ ] Algoritmo del dígito verificador
- [ ] Catálogos de E, T y tipología de construcción vigentes
- [ ] Formato real del recibo oficial de Tesorería
- [ ] Quién firma las cédulas y organigrama de la Dirección de Catastro
- [ ] Tarifas vigentes y unidad de cobro (MXN o UMA)

### 12.3 Pendientes del equipo

- [ ] Aprobar esta ERS o comentar cambios
- [ ] Crear cuentas de sandbox: Openpay, Twilio, MapTiler y dos proveedores de identidad
- [ ] Confirmar quiénes del equipo ya programan en Rust
- [ ] Decidir si el acta de nacimiento entra como requisito (no está en el PDF original)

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

Esta sección agrega lo que faltaba al alcance original. El modelo de datos vive en la migración `db/002_servicios_firmas.sql`, ya validada contra el esquema base.

### 13.1 Requerimientos funcionales nuevos

| ID | Requerimiento | Actor |
| --- | --- | --- |
| RF-40 | Al seleccionar una vivienda o lote (en el mapa o en el selector), el ciudadano consulta sus recibos de luz, agua y predial: resumen por servicio e historial por periodo. | Ciudadano |
| RF-41 | El ciudadano vincula un contrato de servicio (RPU de CFE, cuenta de CMAS) a un predio suyo y puede subir el PDF de un recibo. | Ciudadano |
| RF-42 | Ventanilla captura recibos y carga archivos de convenio por lote; cada recibo registra su origen. | Ventanilla |
| RF-43 | Todo documento emitido (cédula, no adeudo, recibo oficial, orden de pago) se firma con Ed25519 sobre una carga canónica y lleva un QR verificable. | Sistema |
| RF-44 | Cada documento tiene vigencia según su tipo: cédula 90 días, no adeudo 60 días, orden de pago con fecha límite obligatoria; recibo y acuse sin vencimiento. Emitir uno nuevo sustituye al vigente anterior. | Sistema |
| RF-45 | El verificador público muestra el estado efectivo (vigente, vencido, sustituido, cancelado) y registra cada consulta con la IP anonimizada. | Público |
| RF-46 | Inicio de sesión según la plantilla SND «Medios de autenticación»: correo y contraseña, e.firma para personal, Llave MX como opción futura. | Todos |
| RF-47 | La revisión de ventanilla sigue la plantilla SND de back office: barra de etapas, datos en rejilla, documentos con «Ver archivo», pregunta «¿La información es correcta?» y Volver / Siguiente. | Ventanilla |

### 13.2 Modelo de datos (migración 002)

- **Servicios.** `catalogo.proveedor_servicio`, `padron.contrato_servicio` (sin traslapes de vigencia por proveedor y cuenta) y `padron.recibo_servicio` (un recibo por contrato y periodo). La vista `padron.v_recibos_predio` une recibos de servicios con el historial predial; usa `security_invoker`, así que respeta RLS.
- **Firmas.** `seguridad.llave_firma` guarda solo la clave pública, su huella, titular y vigencia. La clave privada vive en KMS/HSM y nunca entra a la BD.
- **Documentos.** `tramites.documento_emitido` guarda UUID público, folio, SHA-256 del PDF, carga firmada, firma, llave, firmante, vigencia y sustitución. Triggers validan que la llave esté vigente y sin revocar, que el firmante sea su titular y que solo el Director firme cédulas y constancias. El registro es inmutable una vez emitido.
- **QR.** `https://[DOMINIO]/v/<uuid>?s=<firma>`. El verificador recalcula la firma con la clave pública; no depende de la BD para probar autenticidad.

### 13.3 Integración con CFE y CMAS

Ninguno ofrece API pública ni sandbox. Los recibos entran por cuatro vías: archivo de convenio, carga del ciudadano, captura en ventanilla o un proveedor simulado para pruebas. El campo `origen` queda en cada recibo y se muestra en pantalla. El pago de luz y agua se hace en los canales del proveedor; solo el predial se cobra por Openpay.

### 13.4 Guías de interfaz

- **Chips de estado con ancho fijo:** 168 × 26 px, o 112 × 22 px en la variante chica; texto centrado y recortado con elipsis. Todos los estados miden lo mismo.
- **Formularios sin saltos:** cada campo reserva su fila de ayuda o error (mínimo 19 px). El error cambia el color del borde con una sombra interior, sin cambiar el grosor. Mostrar u ocultar un error no mueve el diseño (medido: 0 px).
