# Tareas de César

**Módulos:**
- **Cuentas y acceso (RF-CTA):** registro, inicio de sesión, recuperación, segundo factor (TOTP) y e.firma del personal; registro de la persona moral (RF-MOR-01 y 02).
- **Administración y bitácora (RF-ADM, RF-ROL):** usuarios, roles y permisos, catálogos, tarifas, trabajos en segundo plano y bitácora.

Código:
- **Backend:** `Dominio/Cuentas`, `Dominio/Administracion`, `Dominio/Catalogos` (sin `Valores.cs`) y `Dominio/Trabajos`.
- **Pantallas:** las de acceso en `_publico`, y `personal/{usuarios,roles,bitacora,catalogos,tarifas,trabajos,identidades}`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS. Fue una lectura estática: confirma cada falla con una prueba antes de arreglarla.

**Estado de los requisitos según esa revisión:**

| Estado | Requisitos |
| --- | --- |
| Hechos | RF-CTA-01, 02, 03, 04, 07, 09, 11, 12 y 13; e.firma del personal; RF-MOR-01 y 02; RF-ROL-01 |
| Parciales | RF-CTA-05 (RENAPO), 06, 08 y 10; RF-ADM-01 y 02; RF-ROL-02 |

---

## Abiertas

### CES-3. Se puede dar a GES o DIR un permiso de administración

- [ ] **Prioridad:** alta · **Requisito:** RF-ROL-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Core y SQL dejan asignar `usuario:administrar:todos` a un rol personalizado con base GES o DIR (`Catastro.Core/Administracion/Administracion.cs:321`, `db/migrations/0052_reparto_casos.sql:36`). Las rutas sí revisan el permiso (`AdministracionModulo.cs:145`), pero el rol lo tendría.

**Qué hacer.** Rechazar esa asignación en Core y en la base: solo ADM administra usuarios, roles, catálogos y trabajos (ERS §14.1).

**Cómo comprobarlo.** Prueba de integración: crear un rol personalizado con base GES y ese permiso da 422, y el `CHECK` de la base también lo rechaza.

### CES-4. Un código TOTP se puede usar dos veces y el enrolamiento no cuenta los fallos

- [ ] **Prioridad:** alta · **Requisito:** RF-CTA-08
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- La verificación no guarda el paso de 30 segundos ya usado (`Dominio/Cuentas/Servicio.cs:247`).
- Un código incorrecto al enrolar no suma fallos (`Servicio.cs:286`).

**Qué hacer.** Guardar el último paso aceptado por cuenta, rechazar uno igual o anterior, y contar los fallos del enrolamiento.

**Cómo comprobarlo.** Prueba: el mismo código entra una sola vez, y cinco fallos al enrolar bloquean igual que en el ingreso.

### CES-5. El bloqueo por intentos pierde fallos cuando llegan al mismo tiempo

- [ ] **Prioridad:** alta · **Requisito:** RF-CTA-06
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `Servicio.cs:127` lee el contador y después guarda un valor absoluto (`Infra/Postgres/Cuentas.cs:337`).
- Una contraseña demasiado corta sale antes de contarse (`CuentasModulo.cs:110`).

**Qué hacer.** Incrementar en la base de forma atómica (`SET intentos = intentos + 1 … RETURNING`) y contar también las contraseñas cortas.

**Cómo comprobarlo.** Prueba con cinco intentos en paralelo: la cuenta queda bloqueada.

### CES-6. Las acciones sensibles no piden el segundo factor reciente

- [ ] **Prioridad:** alta · **Requisito:** RF-CTA-08
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La sesión calcula `Elevada` y se la devuelve a la web (`Dominio/Sesiones/Sesion.cs:34`, `CuentasModulo.cs:129`), pero las guardas solo revisan que hubo segundo factor en algún momento de la sesión.

**Qué hacer.**
- Definir la lista de operaciones sensibles (firmar, autorizar, cambiar roles y cancelar recibos).
- Exigir en ellas la elevación reciente, con un error que la web sepa mostrar.

**Cómo comprobarlo.** Prueba con el reloj simulado: con la elevación vencida, firmar pide confirmar otra vez.

### CES-7. El ingreso revela que una cuenta está bloqueada antes de revisar la contraseña

- [ ] **Prioridad:** media · **Requisito:** RF-CTA-10
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El estado de la cuenta se evalúa antes que la contraseña (`Servicio.cs:127`, `Catastro.Core/Cuentas/Cuentas.cs:30`).

**Qué hacer.** Si las credenciales son incorrectas, dar la misma respuesta para una cuenta bloqueada que para una inexistente.

**Cómo comprobarlo.** Prueba: con una contraseña incorrecta, una cuenta bloqueada y una que no existe reciben la misma respuesta.

### CES-8. La recuperación no espera entre solicitudes

- [ ] **Prioridad:** media · **Requisito:** RF-CTA-07
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Cada solicitud válida crea otro enlace y encola otro correo (`Servicio.cs:166`).

**Qué hacer.** Poner una ventana por cuenta (por ejemplo, un correo por minuto) sin cambiar la respuesta 202.

**Cómo comprobarlo.** Diez solicitudes seguidas responden 202 y encolan un solo correo.

### CES-9. El verificador de la bitácora acepta una cadena con ramas

- [ ] **Prioridad:** media · **Requisito:** RF-ADM-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `db/migrations/0032_verificar_bitacora_rapida.sql:11` revisa el hash de cada fila y que exista la anterior, pero dos filas que siguen al mismo hash pasan como válidas.

**Qué hacer.** Marcar la cadena como rota si un hash tiene más de un sucesor.

**Cómo comprobarlo.** Prueba: insertar a mano, como dueño de la base, una rama: el verificador la reporta.

### CES-10. Falta editar y dar de baja usuarios

- [ ] **Prioridad:** media · **Requisito:** RF-ADM-01
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La ficha (`routes/personal/usuarios/$id.tsx:42`) deja cambiar el rol, bloquear y reiniciar factores. No hay edición de datos ni baja.

**Qué hacer.** Agregar la edición de datos y una baja lógica, con auditoría y revocación de sesiones. Si es Gestor, sus casos vuelven al reparto (RF-CAS-06).

**Cómo comprobarlo.** Prueba de integración: la baja cierra las sesiones, conserva el historial y libera los casos.

### CES-11. Una carga fallida en «Mi identidad» deja el archivo huérfano

- [ ] **Prioridad:** media · **Requisito:** RF-MOR-01
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `Dominio/Cuentas/Identidad.cs:196` guarda el archivo antes de volver a revisar el estado y de confirmar en la base.

**Qué hacer.** Igual que DIO-6: registrar primero la intención y limpiar si falla.

**Cómo comprobarlo.** Con el almacenamiento simulado, un fallo posterior no deja el archivo.

### CES-12. La e2e de la persona moral no prueba corregir un documento

- [ ] **Prioridad:** baja · **Requisito:** RF-MOR-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `apps/web/e2e/fases-bpmn.spec.ts:91` solo revisa que aparezcan los botones.

**Qué hacer.** Subir un documento de reemplazo y comprobar que la pantalla vuelve a «Por revisar».

**Cómo comprobarlo.** La e2e pasa en escritorio y en teléfono.

---

## Reportado por otros

### CES-1. La CURP solo se revisa por su formato: falta confirmar con RENAPO que es de una persona real

- [ ] **Prioridad:** alta · antes tarea 18 de `pendientes.md`
- **Área:** 2, cuentas (César, RF-CTA-05). La parte de la INE es del área 5 (Diony, RF-DOC-03). Lo pidió Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Síntoma.** Al registrarse se puede dar una CURP inventada: si tiene el formato correcto y el dígito verificador cuadra, el sistema la acepta. Nada confirma que exista ni que sea de quien se registra.

**Lo que hay hoy (comprobado).**
- **Formato, sí.** `Curp.Nueva` (`Catastro.Core/Valores/Identidad.cs`) revisa la estructura de 18 caracteres, que la fecha exista, el sexo, la entidad de nacimiento y el dígito verificador. El registro la llama en `Dominio/Cuentas/Modelo.cs` (líneas 82 y 105).
- **RENAPO, solo preparado.** La interfaz `IValidadorCurp` (`Catastro.Core/Puertos.cs`, línea 151) ya existe, con las respuestas `Valida(NombreCompleto)`, `NoEncontrada` y dada de baja; un timeout es excepción, nunca «no existe». **No hay ninguna implementación ni se registra en `Program.cs`**, así que nadie la llama.
- **QR de la INE.** No hay lectura del QR ni consulta a la Lista Nominal en el código (RF-DOC-03).
- **Por qué no se llama directo a RENAPO.** RENAPO e INE no tienen API pública: la página de gob.mx es para personas, con captcha, y el servicio web oficial es solo para dependencias con convenio. La ERS (§9.1) dice que se usa un **proveedor de verificación con sandbox**: para CURP, Didit (500 consultas gratis al mes) o Argos; para la INE, Verifik o Incode.

**Cómo arreglarlo.**
1. **Elegir proveedor y su sandbox.** Las llaves las da Pako y van solo en `.env`, con su entrada vacía en `.env.example`. Nunca se suben.
2. **Adaptador `IValidadorCurp`** en `Infra/` (por ejemplo, `RenapoDidit.cs`), con el mismo patrón que el correo en `Program.cs` (líneas 106 a 115): si hay llave, el proveedor real; si no, un doble (`RenapoFalso`) que responde con fixtures. Así local, CI y las pruebas funcionan sin llaves.
3. **Dónde llamarlo.** No dentro de una transacción (regla de AGENTS.md):
   - **al registrarse**, después de validar el formato: `NoEncontrada` o dada de baja se rechaza con 422 en el campo `curp`;
   - si existe, comparar el nombre que regresa con el declarado; si no coincide, la cuenta va a revisión manual del Gestor, no se rechaza sola.
   - **Si el proveedor no responde,** no se bloquea el registro: se marca para reintentar con la cola `auditoria.cola_trabajo` o se manda a revisión manual.
4. **INE (Diony):** leer el QR de la credencial que se sube en el expediente o en la identidad, consultar la Lista Nominal con el proveedor y comparar la CURP y el nombre con los de la cuenta. Lo que no cuadre va a revisión manual, como hoy.
5. **Datos ficticios.** Las CURP del padrón las genera `Catastro.Datagen`: tienen formato válido, pero no son de nadie. Solo se usa el sandbox con sus CURP de prueba, **nunca CURP reales de personas**.
6. **Pruebas:**
   - unitarias del adaptador con respuestas grabadas en `tests/fixtures/` (coincide, no existe, dada de baja, timeout);
   - integración del registro con el doble.
7. Actualizar RF-CTA-05 y RF-DOC-03 en la ERS, y agregar la entrada en `docs/registro-cambios.md`.

**Cómo comprobarlo.**
- Registrarse con una CURP de formato válido que el sandbox marca como inexistente: 422 en el campo CURP.
- Con una CURP de prueba válida pero otro nombre: la cuenta queda «por revisar».
- Con el proveedor caído: el registro no se rompe.

### CES-2. El Administrador no puede ver la actividad de un usuario en particular

- [ ] **Prioridad:** media · antes tarea 16 de `pendientes.md`
- **Área:** 2, seguridad y bitácora (César). Lo pidió Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Qué se pide.** Que el Administrador pueda elegir un usuario y ver **todo lo que hizo**: sus cambios (trámites, casos, documentos, pagos, roles…) y sus solicitudes a la API, en orden de fecha.

**Lo que hay hoy (comprobado).**
- **La API ya lo permite y el contrato ya lo describe.** `GET /api/v1/bitacora` y `GET /api/v1/solicitudes` aceptan `?usuario=<id>` (`ConsultaBitacora` y `ConsultaSolicitudes` en `Dominio/Administracion/Modelo.cs`; el filtro está en `Infra/Postgres/Administracion.cs`, línea 298). El cliente generado ya trae el parámetro. **No hace falta tocar la base, la API ni `openapi.json`.**
- **La pantalla no lo usa.** `apps/web/src/routes/personal/bitacora.tsx` solo filtra por entidad, fechas, método y estado HTTP: su `validateSearch` no tiene `usuario`, y `TablaCambios` (`components/bitacora/TablaCambios.tsx`) no lo manda. La columna «Usuario» de la tabla muestra el correo, pero no se puede filtrar por él.
- **La ficha del usuario no lleva a su actividad.** `routes/personal/usuarios/$id.tsx` muestra rol, estado y bloqueo, pero no tiene un enlace a la bitácora de esa persona.
- Los permisos están bien: el ADM tiene `bitacora:leer:todos`, y el DIR también.

**Cómo arreglarlo (solo web).**
1. En `bitacora.tsx`, agregar `usuario: z.coerce.number().int().positive().optional().catch(undefined)` al `validateSearch` y pasarlo a `TablaCambios` y a la tabla de solicitudes, que lo mandan como `usuario` a la API. Al cambiar de pestaña (cambios ↔ solicitudes), el filtro de usuario se conserva.
2. Mostrar el filtro activo arriba de la tabla («Actividad de ana@…», con un botón para quitarlo). Para elegir al usuario sirve un buscador con `GET /usuarios?q=`, que ya existe.
3. En la columna «Usuario» de la bitácora, que el correo sea un enlace a `/personal/bitacora?usuario=<id>`.
4. En la ficha `usuarios/$id.tsx`, un botón «Ver su actividad» que lleve a `/personal/bitacora?usuario=<id>`.
5. Cero brincos: el aviso del filtro reserva su renglón aunque no haya filtro.

**Cómo comprobarlo.**
- Con `adm@`, en Usuarios abrir a `ges@` y presionar «Ver su actividad». La bitácora solo muestra renglones de `ges@`, la URL dice `?usuario=<id>`, y en la pestaña Solicitudes HTTP sigue filtrado.
- Una e2e con la API simulada que revise que la petición a `/api/v1/bitacora` lleva `usuario=` y que nada brinca al poner o quitar el filtro (escritorio y teléfono).

---

## Hechas

Nada todavía.
