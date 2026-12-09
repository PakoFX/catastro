# Tareas de Eve

**Módulos:**
- **Vinculación de predios (RF-VIN):** ligar predios a una cuenta, copropiedad, folio del recibo y validar identidad.
- **Movimientos catastrales (RF-MOV):** altas, bajas, fusiones, subdivisiones, cambio de propietario con oposición e historial del predio.
- **Predios de terceros (RF-MOR-03 a 05):** notarías y cartas poder.

Código:
- **Backend:** `Dominio/Predios` (sin las teselas) y `Dominio/Ordenes`.
- **Pantallas:** `_mapa/mis-predios`, `components/predios` y `personal/ordenes`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS. Fue una lectura estática: confirma cada falla con una prueba antes de arreglarla.

**Estado de los requisitos según esa revisión:**

| Estado | Requisitos |
| --- | --- |
| Hechos | RF-VIN-01 a 04; RF-MOV-01, 05, 09, 10 y 12; el retiro de RF-MOV-07 |
| Parciales | RF-VIN-05; RF-MOV-02, 03, 04, 06, 08 y 11; RF-MOR-03, 04 y 05 |

---

## Abiertas

### EVE-1. Basta con ver un predio para abrirle un movimiento

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV, RF-MOR-03
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Para abrir un movimiento se usa la misma consulta que para pedir una cédula (`Dominio/Ordenes/Servicio.cs:108`, `Infra/Postgres/Tramites.cs:195`). No se exige ser titular ni representante, así que alguien que solo sigue un predio ajeno podría abrir una baja o una fusión.

**Qué hacer.** Revisar en la API que quien abre el movimiento sea titular o tenga representación acreditada, y que la pantalla no ofrezca la opción a quien no la tiene.

**Cómo comprobarlo.** Prueba de integración: quien sigue un predio puede consultarlo, pero abrir un movimiento le da 403.

### EVE-2. La subdivisión puede dar al lote 1000 la clave `100`

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV-04
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `Infra/Postgres/Ordenes.cs:357` hace `lpad((max(lote) + 1)::text, 3, '0')`. Comprobado: `lpad` recorta a 3 caracteres, así que «1000» queda como «100», una clave que ya existe.

**Qué hacer.** Revisar antes de activar que alcanzan las claves de la manzana. Si no alcanzan, rechazar la subdivisión completa.

**Cómo comprobarlo.** Prueba con una manzana con lote 990 y una subdivisión de 20 lotes: se rechaza y el predio madre sigue activo.

### EVE-3. La fusión acepta un perímetro distinto a la unión de los predios

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV-03
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Se propone la unión de los predios, pero al autorizar se aplica el polígono editado (`Infra/Postgres/Tramites.cs:354`, `Dominio/Ordenes/Servicio.cs:436`).

**Qué hacer.** Cotejar el trazo con la unión, con una tolerancia, y rechazar si deja fuera o agrega superficie.

**Cómo comprobarlo.** Prueba: un trazo que deja fuera un pedazo o que se pasa de la unión se rechaza; la unión exacta se autoriza.

### EVE-4. El alta avanza sin el resultado de la visita

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV-08
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El trazo y el envío a autorización no revisan la visita (`Dominio/Ordenes/Servicio.cs:274` y `:292`).

**Qué hacer.** Exigir una visita con resultado procedente antes de enviar el plano a autorización.

**Cómo comprobarlo.** Probar los cuatro casos de la visita: si no hay visita, si está pendiente o si fue improcedente, se bloquea; si fue procedente, avanza.

### EVE-5. Quien vendió su parte puede conservar el acceso por medio de otro cotitular

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV-11
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Al transferir, la depuración compara `propietario_id` (`db/migrations/0036_cobros_y_cambio_propietario.sql:181`), pero la RLS da acceso por `persona_id` (`0042_predial_y_exentos.sql:221`).

**Qué hacer.** Revisar los dos al transferir.

**Cómo comprobarlo.** Prueba: quien deja de ser dueño pierde el acceso y el cotitular que sigue lo conserva.

### EVE-6. Seguir un predio ajeno se traba cuando el predio cambia de dueño

- [ ] **Prioridad:** alta · **Requisito:** RF-MOR-03
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La lectura exige que quien aceptó siga siendo el dueño, pero la fila se queda en `aceptado` y no deja pedir de nuevo (`db/migrations/0042_predial_y_exentos.sql:139` y `:202`).

**Qué hacer.** Invalidar la aceptación al transferir el predio y permitir una solicitud nueva.

**Cómo comprobarlo.** Después del cambio de dueño se puede pedir otra vez, y el acceso vuelve solo cuando el nuevo dueño acepta.

### EVE-7. La representación solo acepta la clave `CARTA_PODER` (carta simple)

- [ ] **Prioridad:** alta · **Requisito:** RF-MOR-04, RF-MOR-05
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El expediente pide una sola clave de documento, catalogada como carta simple (`db/migrations/0010_tramites.sql:61`, `0042_predial_y_exentos.sql:82`, `Infra/Postgres/Documentos.cs:24`). La ERS pide un instrumento público o una carta poder **notariada**.

**Qué hacer.** Aceptar cualquiera de los dos documentos válidos según el requisito, y que la pantalla diga cuál se necesita.

**Cómo comprobarlo.** Probar el alta, la cédula y la constancia de un predio ajeno con instrumento, con carta poder notariada y sin acreditación (este último se rechaza).

### EVE-8. Faltan las sugerencias de predios por CURP o RFC y que el Gestor decida las coincidencias por nombre

- [ ] **Prioridad:** alta · **Requisito:** RF-VIN-05
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El diálogo pide el identificador y el folio desde el inicio (`components/predios/DialogoVincular.tsx:25`). Si el nombre no coincide, regresa un conflicto y manda a validar la identidad (`Dominio/Predios/Servicio.cs:100`). No hay sugerencias ni una bandeja para el Gestor.

**Qué hacer.**
- Sugerir los predios por la CURP o el RFC de la cuenta, con datos mínimos y sin dar acceso.
- Vincular con el folio.
- Mandar las coincidencias solo por nombre a revisión de un Gestor.

**Cómo comprobarlo.** Probar con CURP, con RFC y con homónimos. Una sugerencia no deja ver el predio hasta vincularlo.

### EVE-9. La oposición al cambio de propietario solo la puede hacer el dueño, no un vecino

- [ ] **Prioridad:** alta · **Requisito:** RF-MOV-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La política exige ser el titular vigente (`db/migrations/0025_cambio_propietario.sql:98`), y la ERS habla de oposición vecinal.

**Qué hacer.** Definir quién puede oponerse (por ejemplo, el titular de un predio colindante) y aplicarlo en la RLS y en la API.

**Cómo comprobarlo.** Probar con un vecino con derecho, con un tercero y fuera de plazo: solo el primero dentro de plazo puede oponerse.

### EVE-10. El límite de intentos al vincular falla con solicitudes simultáneas

- [ ] **Prioridad:** media · **Requisito:** RF-VIN-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El servicio cuenta los intentos y los inserta por separado (`Dominio/Predios/Servicio.cs:96`).

**Qué hacer.** Serializar el control por cuenta, con un bloqueo de fila o un contador atómico.

**Cómo comprobarlo.** Con solicitudes en paralelo no se pasa del máximo.

### EVE-11. No se puede cambiar la clasificación de un bien municipal, ejidal o institucional

- [ ] **Prioridad:** media · **Requisito:** RF-MOV-06
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La categoría solo se fija en el alta de oficio (`Infra/Postgres/Predial.cs:98`).

**Qué hacer.** Agregar un movimiento para modificarla, con la autorización del Director y su registro en la bitácora.

**Cómo comprobarlo.** El Gestor lo propone y solo el Director lo autoriza.

---

## Reportado por otros

### EVE-12. Al dueño no le llega ningún correo cuando piden el cambio de propietario de su predio

- [ ] **Prioridad:** media · **Requisito:** RF-MOV-02, RF-MOV-11
- **Encontrado:** 2026-12-08, por Pako (área 3)
- **Quién la toma:** —

**Qué hay hoy.**
- Al pagar el cambio de propietario se abre el plazo de oposición de 15 días hábiles (`Dominio/Pagos/Servicio.cs:222`, `AbrirOposicion`). El dueño actual solo se entera si entra a Mis predios, donde `components/predios/AvisoOposiciones.tsx` le muestra el aviso (con `GET /predios/mios/oposiciones` y `tramites.oposiciones_pendientes()`).
- `Correos.cs` solo tiene avisos para quien inició el trámite. Un dueño con cuenta que no entra en esos 15 días pierde la oportunidad de oponerse sin saberlo.
- A los dueños sintéticos del padrón, sin cuenta ni correo, no se les avisa. Así debe ser: para ellos basta con el documento que revisa el Gestor.

**Qué hacer.**
1. Al abrir el plazo, encolar, en la misma transacción y con `tx.Encolar`, un correo para cada titular vigente del predio **que tenga cuenta con el predio vinculado**. Los que no tengan cuenta se saltan sin error.
2. Agregar la plantilla en `Correos.cs` (por ejemplo, `AvisoOposicion`). Debe decir solo:
   - que se pidió un cambio de propietario sobre su predio;
   - la clave;
   - la fecha límite para oponerse;
   - el enlace a Mis predios.

   Sin el nombre del comprador ni el motivo, igual que los otros avisos, que no llevan detalles.
3. Si la oposición se vuelve vecinal (EVE-9), avisar también a los colindantes con cuenta.

**Cómo comprobarlo.**
- Prueba de integración: con dos cuentas, B dueña del predio vinculado y A que pide la compra. Al pagar A, se encola un correo para B y ninguno para un dueño sin cuenta.
- En local, con `make pagar FOLIO=…`, el correo de B aparece en la cola (`auditoria.cola_trabajo`).

---

## Hechas

Nada todavía.
