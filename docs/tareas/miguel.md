# Tareas de Miguel

**Módulos:**
- **Casos y bandeja (RF-CAS):** la bandeja del Gestor, el reparto, la reasignación, y la captura y firma de la cédula.
- **Administración y bitácora (RF-ADM-01 y 02):** usuarios del personal, catálogos, tarifas, calendario de días inhábiles, cola de trabajos y bitácora. Los recibió de César el 2026-12-08; roles y permisos siguen con César.

Código:
- **Backend:** `Dominio/Tramites` (casos y captura), la parte de usuarios, bitácora y calendario de `Dominio/Administracion`, `Dominio/Catalogos` (sin `Valores.cs`), `Dominio/Trabajos`, `Trabajos/Worker.cs` y `Auditoria/Auditor.cs`.
- **Pantallas:** `personal/{bandeja,usuarios,bitacora,catalogos,tarifas,trabajos}`, `CapturaCedula` y `FirmaDirector`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS. Fue una lectura estática: confirma cada falla con una prueba antes de arreglarla. Según esa revisión:
- **Hechos:** RF-CAS-01, 02, 03, 05 y 06, y RF-TRA-11.
- **Parcial:** RF-CAS-04.
- **De lo que recibió de César:** RF-ADM-01 (falta editar y dar de baja usuarios) y RF-ADM-02 (verificador) parciales.

---

## Abiertas

### MIG-1. Una constancia devuelta puede quedar atrapada en observaciones

- [ ] **Prioridad:** alta · **Requisito:** RF-CAS-04
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- La devolución cambia el estado (`Dominio/Tramites/Servicio.cs:328`), pero los adjuntos aprobados no se pueden reemplazar (`Catastro.Core/Tramites/Documentos.cs:192`, `Servicio.cs:134`).
- Si todos están aprobados y no se pidió un documento nuevo, el solicitante no tiene nada que corregir (`routes/_publico/mis-tramites/$folio.tsx:63`).

**Qué hacer.** Que la devolución diga qué requisito se reabre, o que obligue a pedir un documento.

**Cómo comprobarlo.** Prueba de integración: devolver una constancia, que el solicitante la corrija y que vuelva a firma sin pagar otra vez.

### MIG-2. La API da la firma por hecha con cualquier llave, pero el worker solo firma con una

- [ ] **Prioridad:** alta · **Requisito:** RF-TRA-10
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `Servicio.cs:296` y `:314` aceptan al Director con cualquier llave vigente y pasan el trámite a emitido.
- El worker usa un solo `IFirmador` (`Dominio/Tramites/Emision.cs:57`) y falla si la llave es de otra persona.

**Qué hacer.** Resolver la llave del mismo modo en los dos pasos: el worker firma con la llave del Director que autorizó.

**Cómo comprobarlo.** Prueba con dos Directores con llave vigente: los dos emiten, y un reintento de una emisión fallida termina bien.

### MIG-3. Las autorizaciones de baja y cambio de propietario no se pueden devolver para corregir (con Eve)

- [ ] **Prioridad:** alta · **Requisito:** RF-CAS-04
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- En baja y cambio de propietario, la pantalla solo ofrece el rechazo definitivo (`components/editor/AccionesOrden.tsx:89`).
- La devolución genérica regresa la orden a `en_trazo` (`Catastro.Core/Ordenes/Ordenes.cs:77`), y esos movimientos no se trazan.

**Qué hacer.** Agregar una transición «devolver para corregir» por tipo de movimiento y mostrar el motivo en la bandeja. Las reglas del movimiento son de Eve: acuérdenlo antes.

**Cómo comprobarlo.** El Director devuelve una baja, el Gestor la corrige y la reenvía, y el caso sigue abierto.

### MIG-5. Falta editar y dar de baja usuarios

- [ ] **Prioridad:** media · **Requisito:** RF-ADM-01 · antes CES-10 (César)
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La ficha (`routes/personal/usuarios/$id.tsx:42`) deja cambiar el rol, bloquear y reiniciar factores. No hay edición de datos ni baja.

**Qué hacer.** Agregar la edición de datos y una baja lógica, con auditoría y revocación de sesiones. Si es Gestor, sus casos vuelven al reparto (RF-CAS-06).

**Cómo comprobarlo.** Prueba de integración: la baja cierra las sesiones, conserva el historial y libera los casos.

### MIG-6. El verificador de la bitácora acepta una cadena con ramas

- [ ] **Prioridad:** media · **Requisito:** RF-ADM-02 · antes CES-9 (César)
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `db/migrations/0032_verificar_bitacora_rapida.sql:11` revisa el hash de cada fila y que exista la anterior, pero dos filas que siguen al mismo hash pasan como válidas.

**Qué hacer.** Marcar la cadena como rota si un hash tiene más de un sucesor.

**Cómo comprobarlo.** Prueba: insertar a mano, como dueño de la base, una rama: el verificador la reporta.

---

## Reportado por otros

### MIG-4. En la bandeja no se pueden ver los trámites de una persona en particular

- [ ] **Prioridad:** media · antes tarea 19 de `pendientes.md`
- **Área:** 6, atención del personal: bandeja (Miguel). Lo pidió Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Qué se pide.** Que el Gestor y el Director puedan ver **todos los trámites de un ciudadano** (los que pidió o de los que es titular) y **todos los que atendió un Gestor**.

**Lo que hay hoy (comprobado).**
- `GET /api/v1/tramites` (bandeja, permiso `tramite:ver:todos`, GES y DIR) solo filtra por `estado`, `tipo`, `abiertos` y `caso` (`libres` o `mios`). `caso=mios` solo da los del Gestor que consulta, no los de otro.
  - Filtro: `FiltroTramites` en `Catastro.Core/Tramites/Tramites.cs`, línea 294.
  - Consulta: `Infra/Postgres/Tramites.cs`, cerca de la línea 229.
- Cada renglón ya trae `titular` y `asignado` (`ResumenTramite`), pero no se puede filtrar por ellos.
- Dentro de cada trámite ya se ve quién hizo cada paso (punto 2 de la revisión del profe, hecho).
- El Administrador **no** ve trámites, por separación de funciones. Para él, ver lo que hizo cada usuario es MIG-7 (bitácora).

**Cómo arreglarlo.**
1. **Core:** agregar a `FiltroTramites` `long? Gestor` (usuario asignado) y `string? Persona` (CURP o RFC exactos del titular o del solicitante).
2. **API:** parámetros `gestor` y `persona` en `GET /tramites`, validados (CURP o RFC con las reglas de Core; si no, 422 con `campos`). En el SQL, `t.asignado_a = @gestor` y un `EXISTS` sobre `padron.persona` por `curp` o `rfc` del titular o del solicitante. Revisar con `EXPLAIN` sobre el padrón completo que use índices.
3. **Contrato:** describir los dos parámetros en `docs/api/openapi.json` y correr `make openapi`.
4. **Web** (`routes/personal/bandeja/index.tsx`):
   - un filtro «Gestor» con `GET /casos/gestores`, que ya existe;
   - un campo «CURP o RFC» con validación Zod;
   - los dos en `validateSearch`, para que se puedan compartir por URL.
   - Cero brincos al aplicar el filtro.
5. **Pruebas:**
   - integración: GES y DIR filtran bien, CIU y ADM reciben 403, y una CURP inválida da 422;
   - e2e del filtro en escritorio y teléfono.

**Cómo comprobarlo.** Con `dir@`, en la bandeja elegir un Gestor: solo salen los casos asignados a él. Escribir la CURP de `ciu@`: solo salen sus trámites. Con `adm@`, `GET /tramites?persona=…` da 403.

### MIG-7. El Administrador no puede ver la actividad de un usuario en particular

- [ ] **Prioridad:** media · antes tarea 16 de `pendientes.md` · antes CES-2 (César)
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
