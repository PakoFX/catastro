# Pendientes del equipo

Fallas y tareas abiertas que alguien encontró y que **le tocan a otra persona o área**. Cada IA lee este archivo al empezar (`AGENTS.md`, «Antes de empezar a trabajar»). Si una tarea es de tu área, tómala.

**Cómo se usa:**
- **Tomar una tarea:** pon tu nombre en **Quién la toma**, en el mismo PR donde la arreglas o en uno chico antes.
- **Al terminar:** borra la tarea de aquí en el PR que la arregla. El registro de cambios ya guarda qué se hizo.
- **Algo nuevo que no es tuyo:** agrégalo con el mismo formato: dónde, síntoma exacto, causa comprobada (no supuesta), cómo arreglarlo y cómo comprobarlo.

Lo más nuevo va arriba. Quién lleva cada área: [guia-equipo.md](guia-equipo.md), sección 5.

---

## Revisión del profe (diciembre 2026)

Lo que pidió el profe, revisado contra el código el 2026-12-06:

| # | Lo que dijo el profe | Estado | Tarea |
| --- | --- | --- | --- |
| 1 | «Descargar historial de predial y que pueda ser del año pasado» | **Hecho** (#115, Eve): selector de año y CSV en Recibos del predial | — |
| 2 | «¿Línea del tiempo necesitará modificación?» | **Hecho** (Miguel la API, Diony la web): cada paso dice quién lo hizo; el personal ve el nombre y el ciudadano el rol | — |
| 3 | «Los dos botones de trámites llevan al mismo sitio, ¿está bien?» | **Hecho** (#127 y #128, Eve): cada «Iniciar trámite» lleva a Mis predios con su trámite ya elegido; respuesta al profe: «sí, a propósito: primero eliges el predio» | — |
| 4 | «Registrar qué gestor valida cada uno de los trámites» | **Hecho** (Miguel la API, Diony la web): la ficha del personal dice el Gestor y quién autorizó | — |
| 5 | «Agregar qué se está cobrando al momento del pago, impuestos, etc.» | Hay conceptos y total; faltan subtotal e impuestos | 8 |
| 6 | «Bastante morenista: quitar en el inicio, donde dice tus predios, el color» | **Hecho** (Kat): fotografía aérea y encabezado blanco en `feature/portada-sin-vino` | — |

---

## 20. La Ayuda debe salir de la barra: botón en una esquina o con ícono (Kat)

- **Área:** 1, portal y pantallas (Kat). En la lista de su área ya decía «Nueva sección de Ayuda… fuera de la barra». Lo pidió Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Qué se pide.** Que «Ayuda» deje de ser un enlace más de la barra principal y quede como **un botón en una esquina** o **un ícono**, siempre a la mano, sin competir con Trámites, Mis predios o Recibos.

**Lo que hay hoy (comprobado).**
- `apps/web/src/components/marco/Encabezado.tsx`, línea 49: `<Link to="/ayuda" …>Ayuda</Link>` es un enlace de texto dentro de `<nav aria-label="Principal">`, entre «Recibos» y el botón de sesión. Con sesión de ciudadano la barra tiene 6 enlaces y en teléfono se parte en dos renglones.
- El encabezado lo usan el portal (`Marco.tsx`) y la pantalla de mapa de Mis predios (`MarcoMapa.tsx`).
- **El área de Personal no tiene ninguna ayuda.**
- La página `/ayuda` (`routes/_publico/ayuda.tsx`, «Centro de Ayuda al Contribuyente») y el enlace «Preguntas frecuentes» del pie no cambian.

**Cómo arreglarlo (propuesta; el diseño lo decide Kat con la guía `catastro-diseno`).**
1. Quitar «Ayuda» del `<nav>` principal.
2. Elegir una de dos:
   - **Ícono en el encabezado:** `CircleHelp` de `lucide-react`, que ya se usa en el proyecto, junto al botón de sesión, con `aria-label="Ayuda"` y un tooltip.
   - **Botón flotante:** en la esquina inferior derecha (`fixed bottom-4 right-4`) con ícono y la palabra «Ayuda». En Mis predios no debe tapar los controles del mapa (MapLibre pone zoom y atribución abajo a la derecha), así que ahí va en otra esquina o arriba.
3. Que sea un `<Link to="/ayuda">` real, de al menos 44 × 44 px, con foco visible y contraste AA en los dos temas.
4. Valorar ponerlo también en el área de Personal, con una guía para el personal o la misma página.
5. Cero brincos: la barra no debe cambiar de alto al quitar el enlace, y el botón flotante no se mueve al hacer scroll ni al cargar.

**Cómo comprobarlo.**
- En escritorio y en teléfono, con y sin sesión: la barra ya no dice «Ayuda», el ícono o el botón lleva a `/ayuda`, y un lector de pantalla lo anuncia como «Ayuda».
- En Mis predios no tapa el mapa ni sus controles.
- Las e2e de accesibilidad (`accesibilidad-predios.spec.ts`, `accesibilidad-mapa.spec.ts`) siguen pasando. Las pruebas que buscan `getByRole('link', { name: 'Ayuda' })` siguen funcionando por el `aria-label`.

---

## 19. En la bandeja no se pueden ver los trámites de una persona en particular (Miguel)

- **Área:** 6, atención del personal: bandeja (Miguel). Lo pidió Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Qué se pide.** Que el Gestor y el Director puedan ver **todos los trámites de un ciudadano** (los que pidió o de los que es titular) y **todos los que atendió un Gestor**.

**Lo que hay hoy (comprobado).**
- `GET /api/v1/tramites` (bandeja, permiso `tramite:ver:todos`, GES y DIR) solo filtra por `estado`, `tipo`, `abiertos` y `caso` (`libres` o `mios`). `caso=mios` solo da los del Gestor que consulta, no los de otro.
  - Filtro: `FiltroTramites` en `Catastro.Core/Tramites/Tramites.cs`, línea 294.
  - Consulta: `Infra/Postgres/Tramites.cs`, cerca de la línea 229.
- Cada renglón ya trae `titular` y `asignado` (`ResumenTramite`), pero no se puede filtrar por ellos.
- Dentro de cada trámite ya se ve quién hizo cada paso (tarea 6, hecha).
- El Administrador **no** ve trámites, por separación de funciones. Para él, ver lo que hizo cada usuario es la tarea 16 (bitácora).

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

---

## 18. La CURP solo se revisa por su formato: falta confirmar con RENAPO que es de una persona real (César, con Diony para la INE)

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

---

## 17. El expediente pide subir el «Último recibo de predial pagado», aunque el sistema ya lo consulta (Diony)

- **Área:** 5, trámites del ciudadano: expediente y documentos (Diony). Lo encontró Eve (área 4).
- **Encontrado:** 2026-12-08.
- **Quién la toma:** —

**Síntoma.** Al pedir una cédula o una constancia de no adeudo, el expediente exige subir el documento `PREDIAL` («Último recibo de predial pagado») como obligatorio. La tarjeta de la constancia en la portada dice «Tu recibo predial lo consultamos nosotros», así que la pantalla y el expediente se contradicen.

**Causa (comprobada).** `db/migrations/0010_tramites.sql` (líneas 63 a 73) lo puso como obligatorio en `catalogo.requisito_tramite` para `cedula` y `no_adeudo`, y ninguna migración posterior lo quitó. En una base local con todo migrado hasta la 0057 sigue ahí:

```sql
SELECT r.tipo_tramite, d.clave, r.obligatorio
  FROM catalogo.requisito_tramite r JOIN catalogo.tipo_documento d USING (tipo_documento_id)
 WHERE d.clave = 'PREDIAL';
-- cedula    | PREDIAL | t
-- no_adeudo | PREDIAL | t
```

El documento ya no hace falta: el sistema guarda todo el predial de cada predio (`padron.historial_predial`), con lo pagado, lo que se debe y lo prescrito (RF-PAG-09), y la constancia ya revisa el adeudo por su cuenta. **No confundir** con el folio del último recibo que se pide al **vincular** un predio (RF-VIN-02): ese sí se queda, porque la ERS §14 lo conserva como prueba de que el predio es suyo.

**Cómo arreglarlo.**
1. Decidir con tu persona si se quita de los dos trámites (lo recomendado) o solo de la constancia.
2. Migración nueva con el siguiente número libre (hoy la 0058). No se edita la 0010:
   ```sql
   DELETE FROM catalogo.requisito_tramite
    WHERE tipo_documento_id = (SELECT tipo_documento_id FROM catalogo.tipo_documento WHERE clave = 'PREDIAL')
      AND tipo_tramite IN ('cedula', 'no_adeudo');
   ```
   No se borra el tipo de documento: los expedientes viejos que lo tengan subido lo siguen mostrando.
3. Revisar la lista de «Necesitas» de la cédula en la portada (`apps/web/src/routes/_publico/index.tsx`, de Kat) para que diga lo mismo que el catálogo.
4. Actualizar la tabla de requisitos de la ERS si la menciona, y agregar la entrada en `docs/registro-cambios.md`.

**Cómo comprobarlo.** Con `ciu@`, pedir una constancia de no adeudo: el expediente ya no muestra «Último recibo de predial pagado» y el trámite se puede enviar sin él. En la base, la consulta de arriba no regresa filas. Una prueba de integración del expediente (`Documentos.cs`, requisitos por tipo) que lo compruebe.

---

## 16. El Administrador no puede ver la actividad de un usuario en particular (César)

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

## 14. El rediseño de la captura debe conservar sus nombres legibles, su ancho y el aviso de solo lectura (Kat)

- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) para la demo de la cédula.
- **Encontrado:** 2026-12-07.
- **Quién la toma:** Kat, cuando rediseñe `CapturaCedula.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- Conservación y Terminación son listas con los nombres que manda la API (`conservaciones` y `terminaciones` en `GET /tramites/{folio}/captura`); los méritos y deméritos ya llegan como «Topografía: pendiente fuerte». La web no tiene textos propios para esos códigos: los nombres viven en `Catastro.Core/Tramites/EtiquetasCaptura.cs` (no hay catálogo en la base) y el PDF usa los mismos.
- Cada construcción es un contenedor (`@container`): Tipología ocupa todo el ancho y los demás campos van en dos columnas solo si caben. Las listas llevan `min-w-0` para que el texto no se salga.
- Con la captura en solo lectura sale un aviso con candado: «Cédula emitida: solo lectura», «En firma: solo lectura» o «Solo lectura» con el motivo. Los campos deshabilitados ya no se ven apagados (`disabled:opacity-100`).

**Qué conservar en el rediseño:**
1. Usar las listas de la API, no textos escritos en la web.
2. Que ningún campo se encime ni se corte en escritorio ni en teléfono.
3. El aviso de solo lectura.
4. Las e2e «RF-TRA-11 · la captura se lee con nombres y sin encimarse» y «RF-TRA-11 · la captura de la cédula emitida dice que es solo lectura» en `fases-bpmn.spec.ts` (corren en escritorio y teléfono).

**Cómo comprobarlo.** Con `dir@`, una cédula emitida en la bandeja: la captura dice «Cédula emitida: solo lectura», «Habitacional popular» se lee completo, y Conservación y Terminación dicen «Bueno» y «Obra negra».

---

## 13. El rediseño del trámite del personal y de la bandeja debe conservar reasignar, soltar con motivo, historial del caso y plazo (Kat)

- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) con el reparto y la reasignación (RF-CAS-05, RF-CAS-06, ADR-0010).
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Kat, cuando rediseñe `routes/personal/bandeja/$folio.tsx` o `CasoTramite.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- Componente nuevo `components/tramites/ReasignarCaso.tsx`: elige un Gestor activo (`GET /casos/gestores`, con sus casos abiertos) y pide el motivo (`POST /tramites/{folio}/caso/reasignar`).
- `routes/personal/bandeja/$folio.tsx`: una línea que lo muestra debajo de `CasoTramite`, solo con el permiso `caso:reasignar:todos` (Director) y con el trámite abierto.
- Después (punto 4, 0054): componente nuevo `components/tramites/HistorialCaso.tsx` debajo de los anteriores; en `CasoTramite.tsx` solo el botón «Soltar caso», que ahora abre el diálogo de motivo (la API lo exige); en `routes/personal/bandeja/index.tsx` la columna «Lo lleva» y los días hábiles bajo «Vence» (`dias_habiles` de la API, en rojo con 3 o menos); en `MenuPersonal.tsx`, «Firma de cédulas» lleva a la bandeja con `estado=por_autorizar&tipo=cedula`.

**Qué conservar en el rediseño:**
1. Que solo lo vea quien tiene `caso:reasignar:todos` (no basta el rol: la API decide).
2. La carga de cada Gestor al elegir y el motivo obligatorio (5 caracteres o más).
3. El motivo al soltar, el historial del caso (solo personal) y que el plazo de la bandeja venga de `dias_habiles` (la API cuenta los inhábiles; no se calcula en el navegador).
4. Las e2e «RF-CAS-06 · el Director reasigna…», «RF-CAS-01 · el Gestor suelta su caso…» y «RF-CAS-01 · la bandeja dice quién lleva…» en `fases-bpmn.spec.ts`.

**Cómo comprobarlo.** Con `dir@`, un trámite en revisión que lleve `ges@`: «Reasignar caso», elegir a otro Gestor, escribir el motivo y confirmar. El caso dice «Lo lleva <otro Gestor>».

---

## 12. El rediseño de la captura y la firma debe conservar «Enviar a firma» y «Devolver al Gestor» (Kat)

- **Área:** 1, pantallas del personal (Kat). Lo dejó Miguel (área 6) al llevar la cédula a G7 y D2.
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Kat, cuando rediseñe `CapturaCedula.tsx` y `FirmaDirector.tsx`.

**Qué cambió (mínimo, para no estorbar el rediseño):**
- `CapturaCedula.tsx`: botón «Enviar a firma» (`POST /tramites/{folio}/enviar-a-firma`). Solo sale si la API manda `enviable: true`, y se deshabilita mientras haya cambios sin guardar.
- `FirmaDirector.tsx`: en la cédula, «Devolver al Gestor» en vez de «Regresar con observaciones». Es el mismo `POST /regresar`, pero la API la devuelve al Gestor.
- `lib/tramites.ts`: la ayuda de «Pagado» ya no dice que pasa sola a firma.

**Qué conservar en el rediseño:**
1. El paso «Enviar a firma» en la captura, guiado por `enviable` (no por el estado: la API decide).
2. El aviso de guardar antes de enviar.
3. El texto de la devolución en la cédula.
4. La e2e «BPMN G7 · el Gestor envía a firma la cédula pagada ya capturada» en `fases-bpmn.spec.ts`.

**Cómo comprobarlo.** Con `ges@`, una cédula pagada: se guarda la captura, aparece «Enviar a firma» y pasa a «Por autorizar». Con `dir@`, «Devolver al Gestor» la regresa a «Pagado» con la captura editable.

---

## 11. Documentación que quedó vieja con los cinco roles y los BPMN definitivos

- **Área:** de todos (documentación). La línea de `Catastro.Datagen` es de quien lleve los datos sintéticos.
- **Encontrado:** 2026-12-06, por Miguel, al revisar el área 6 contra `docs/diagramas/bpmn-roles.drawio`.
- **Quién la toma:** —

**Qué está mal (comprobado):**

| Dónde | Dice | Lo correcto |
| --- | --- | --- |
| `docs/guia-equipo.md`, sección 7, último renglón | «El Director no puede autorizar un alta: es correcto, entra con `aut@`» | `aut@` está bloqueada desde la 0034 (ADR-0007) y el Director sí autoriza altas (RF-MOV-08, D5). Quitar el renglón. |
| `docs/guia-equipo.md`, sección 4 | «Migraciones hasta la `0045`» | Hasta la `0050` (la sección 6 ya lo dice bien). |
| `backend/src/Catastro.Datagen/Program.cs:43` | Imprime `not@demo → notaría 7` | La cuenta es `mor@demo.catastro.example` (`Carga.cs:38`) y sí queda ligada; solo el mensaje está viejo. |
| `docs/requerimientos/ERS.md` §14.2, columna «BPMN» | Usa la numeración vieja: S7 para pedir documentos, S8 para la separación de funciones, A2 para los cobros | En `bpmn-roles.drawio`, S7 es «Autorizar una propuesta», S8 es «Predial de un predio» y no hay páginas A; los cobros son D6. Revisar la columna completa contra el archivo. |

**Cómo comprobarlo.** `git grep -n "aut@\|hasta la .0045\|not@demo"` ya no encuentra esas líneas, y cada código de la columna «BPMN» de la §14.2 existe en `bpmn-roles.drawio` con el mismo tema.

---

## 10. En local, sin las llaves de sandbox, ningún pago se puede terminar

- **Área:** 7, pagos y recibos (Jessica).
- **Encontrado:** 2026-12-06, por Miguel, al probar de punta a punta la cédula con las cuentas demo.
- **Quién la toma:** —

**Síntoma.** Con un `.env` salido de `.env.example` (sin `OPENPAY_*`), el ciudadano paga una cédula con SPEI, el cargo queda `in_progress` y el trámite se queda para siempre en «Por pagar». Nadie del equipo sin las llaves de Pako puede probar en local lo que va después del pago (captura, firma, emisión, recibo).

**Causa (comprobada):**
- Sin `OPENPAY_BASE_URL`, `OPENPAY_MERCHANT_ID` u `OPENPAY_PRIVATE_KEY`, la API usa `PasarelaFalsa` (`backend/src/Catastro.Api/Infra/Pasarela.cs:31`).
- `PasarelaFalsa.CrearCargo` deja SPEI y tienda en `in_progress` y la tarjeta en `charge_pending` (`Infra/Openpay.cs:300-307`). Solo se completan llamando `FijarEstado` o con `CompletarTarjetasAlCrear`, y eso solo lo hacen las pruebas (`PagosPruebas.cs:141`): no hay forma de activarlo desde el `.env`.
- `POST /tramites/{folio}/pagos/{id}/verificar` vuelve a consultar la misma pasarela, así que sigue `in_progress`.
- El webhook exige `OPENPAY_WEBHOOK_USER` y `OPENPAY_WEBHOOK_PASSWORD`, vacíos en `.env.example` (responde 401), y además también vuelve a consultar la pasarela.
- En la web, sin llaves públicas ni siquiera sale la opción de tarjeta (tarea 1).

**Cómo arreglarlo (propuesta):** una variable solo para local y test, por ejemplo `PASARELA_COMPLETAR=1`, que haga que `PasarelaFalsa` devuelva `completed` al crear cualquier cargo (lo que hoy hace `CompletarTarjetasAlCrear` solo con tarjeta). Así `verificar_pago` confirma por el camino normal: orden pagada, recibo y avance del trámite. Que solo cuente cuando ya se usa `PasarelaFalsa` (sin llaves), para que nunca toque Openpay de verdad, igual que `PERMITIR_DEMO` solo existe en local y test. Documentarla en `.env.example` y en AGENTS.md («Levantar en local»).

**Mientras tanto (2026-12-07, Miguel):** `make pagar FOLIO=CAT-…` (solo local y test) confirma el SPEI o la tienda que el ciudadano ya pidió, por la conciliación normal. Sirve para demos y para probar lo que va después del pago, pero no cierra esta tarea: la web y las e2e siguen sin poder pagar solas.

**Cómo comprobarlo.** Con `PASARELA_COMPLETAR=1` y sin llaves, el ciudadano paga una cédula con SPEI y el trámite pasa solo de «Por pagar» a «Por autorizar», con su recibo. Sin la variable, todo sigue igual que hoy.

---

## 8. Desglose del cobro con impuestos al pagar (punto 5 del profe)

- **Área:** 7, pagos y recibos (Jessica).
- **Encontrado:** 2026-12-06, revisando los puntos del profe.
- **Quién la toma:** —

**Qué hay.**
- La API ya manda `PagoTramite.conceptos` (`ConceptoPago`: `descripcion`, `monto`) y `monto`.
- La pantalla de pago (`apps/web/src/components/pagos/ResumenOrden.tsx`) pinta cada concepto y el **Total**.
- No hay subtotal, impuestos ni fundamento de cada cobro.
- La ERS (RF-PAG-01, RF-PAG-06) no dice qué impuestos aplican. La tabla `tarifa` solo guarda `concepto` y `monto`.

**Lo que falta decidir (con tu persona y, si cambia la ERS, con Pako):**
- **Qué impuestos o cargos se muestran.** Los derechos municipales por cédula o constancia normalmente no causan IVA, y entonces el desglose diría «IVA: no aplica (derecho municipal)». Si hay un adicional, se indica con su porcentaje y su fundamento.
- **Para el predial:** si el desglose va por bimestre (importe de cada uno) y si se separan recargos.

**Cómo arreglarlo (orden del repo):**
1. Anota la regla en la ERS (RF-PAG-01 y RF-PAG-06).
2. Si hay un impuesto o adicional que calcular: hazlo en `Catastro.Core` con `Dinero` (nunca `double`) y con pruebas, y agrégalo a los conceptos en el backend. El navegador nunca calcula montos.
3. Contrato: agrega a `PagoTramite` lo que haga falta (por ejemplo `subtotal` e `impuestos: ConceptoPago[]`), o deja que los impuestos lleguen como conceptos con una marca. Después, `make openapi`.
4. Web: en `ResumenOrden.tsx`, pon «Subtotal», cada impuesto y el «Total», sin brincos: las filas siempre están. Haz lo mismo en el recibo oficial (RF-PAG-06), que es tuyo.
5. e2e: `pago.spec.ts` con un fixture que traiga impuesto. Arregla antes la tarea 1, o no te correrá en local.

**Cómo comprobarlo.** Al pagar una cédula se ve qué se cobra, el subtotal, el impuesto (o «no aplica») y el total, igual que en el recibo.

---

## 1. Las e2e de pago fallan en local sin llaves de Openpay (RF-PAG-01, RF-PAG-02)

- **Área:** pagos (Jessica). Toca `apps/web/playwright.config.ts`, que es de todos.
- **Encontrado:** 2026-12-06, por Evelyn, al correr el e2e completo para #121, #122 y #123.
- **Quién la toma:** —

**Síntoma.** En local fallan 4 pruebas, en escritorio y teléfono. En el CI pasan:

```
e2e/pago.spec.ts:79  RF-PAG-01 · cambiar de método no mueve nada
e2e/pago.spec.ts:96  RF-PAG-02 · los errores de la tarjeta no empujan nada
  Test timeout of 30000ms exceeded.
  waiting for locator('div.rounded-md.border').filter({ has: getByRole('radio', { name: /Tarjeta de crédito/ }) })
  waiting for getByLabel('Número de tarjeta')
```

**Causa (comprobada).** La opción «Tarjeta de crédito» solo se pinta si hay llaves públicas de Openpay:
- `apps/web/src/lib/openpay.ts:20` → `tarjetaDisponible = Boolean(VITE_OPENPAY_MERCHANT_ID && VITE_OPENPAY_PUBLIC_KEY)`.
- `vite.config.ts` las toma de `OPENPAY_MERCHANT_ID` y `OPENPAY_PUBLIC_KEY` del `.env` de la raíz.
- El CI pone unas falsas en `.github/workflows/ci.yml:93-94`: `mprueba0000000000000` y `pk_prueba00000000000000000000000`.
- En local, quien no tiene las llaves de sandbox de Pako (el `.env` sale de `.env.example` con esas dos vacías) no tiene la opción de tarjeta. Las pruebas la buscan hasta agotar el tiempo.

Las pruebas dependen del `.env` de cada quien, aunque `playwright.config.ts` dice que «no necesitan base ni Openpay».

**Cómo arreglarlo.** Que el servidor de Playwright arranque siempre con las mismas llaves falsas que el CI, sin leerlas del `.env`. En `apps/web/playwright.config.ts`:

```ts
webServer: {
  command: 'bun x vite --port 5174 --strictPort',
  url: 'http://localhost:5174',
  reuseExistingServer: !process.env.CI,
  // Las mismas llaves falsas que el CI: las e2e no dependen del .env de cada quien.
  env: { VITE_OPENPAY_MERCHANT_ID: 'mprueba0000000000000', VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba00000000000000000000000' },
},
```

- `vite.config.ts` ya deja que `process.env` gane sobre el `.env` (`...process.env`), así que no hace falta tocarlo.
- Con eso, las dos líneas de `ci.yml` sobran, pero pueden quedarse.
- Ojo con `reuseExistingServer`: si ya hay un Vite en el 5174 levantado sin llaves, Playwright lo reutiliza y sigue fallando. Ciérralo antes de probar.

**Cómo comprobarlo.** Con un `.env` de la raíz sin llaves de Openpay y nada corriendo en el 5174:

```
cd apps/web && bun run test:e2e
```

Pasan las 4. El resto del e2e sigue igual (hoy: 98 pasan).

---

## 2. `bunx` no existe si bun se instaló con winget (Windows)

- **Área:** de todos: configuración de la web y documentación.
- **Encontrado:** 2026-12-06, por Evelyn.
- **Quién la toma:** —

**Síntoma.** En Windows, con bun instalado con `winget install Oven-sh.Bun`, `bun run test:e2e` no arranca porque Playwright no puede levantar su Vite: `bunx` no se reconoce como comando.

**Causa (comprobada).** Esa instalación trae `bun.exe` pero no el atajo `bunx`. Lo usan:
- `apps/web/playwright.config.ts`: `command: 'bunx vite --port 5174 --strictPort'`.
- `.github/workflows/ci.yml:86`: `bunx playwright install`. En el CI no falla, porque allá sí existe.

**Cómo arreglarlo.** Usar `bun x …` en lugar de `bunx …`. Es lo mismo y funciona en todas las instalaciones.
- En `playwright.config.ts` va junto con la tarea 1.
- En `ci.yml` es opcional.
- Si algún documento dice `bunx`, cámbialo también. Para encontrarlos: `git grep -n bunx`.

**Mientras tanto.** Levanta el servidor a mano antes de las pruebas; Playwright lo reutiliza:

```
cd apps/web && bun x vite --port 5174 --strictPort
```

**Cómo comprobarlo.** Con nada corriendo en el 5174, `bun run test:e2e` arranca solo en una PC con bun de winget.

---

## 3. Revisión de accesibilidad con axe en las demás pantallas (Fase 10)

- **Área:** cada quien, sus pantallas.
- **Encontrado:** 2026-12-06. Las de predios ya están cubiertas (#123).
- **Quién la toma:** una persona por área. Pon aquí tu nombre y tus pantallas.
  - **Pako (área 3), hecho:** visor municipal, editor de trazos, zonas y valores, y estadísticas, en `apps/web/e2e/accesibilidad-mapa.spec.ts`.

**Qué falta.** La casilla del `PLAN.md` «Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas» sigue abierta. Solo están cubiertas Mis predios y Recibos del predial (`apps/web/e2e/accesibilidad-predios.spec.ts`). Faltan, por lo menos:
- **Público:** portada (`/`), ingreso, registro, recuperar contraseña, verificar documento (`/verificar` y `/v/$uuid`), ayuda, privacidad, términos y accesibilidad.
- **Ciudadano:** Mis trámites, iniciar trámite y pago (la pantalla de pago necesita antes la tarea 1).
- **Personal:** bandejas del Gestor y del Director, cobros y emisión. (Estadísticas, visor municipal, editor de trazos y zonas y valores ya están.)

**Cómo se hace (5 a 15 minutos por pantalla):**
1. Copia `apps/web/e2e/accesibilidad-predios.spec.ts` a `accesibilidad-<área>.spec.ts`. Ya trae:
   - `conTema(page, 'claro' | 'oscuro')`: pone el tema antes de cargar.
   - `revisar(page)`: corre axe con WCAG 2.1 A/AA y, si falla, imprime cada regla con su selector.
2. Cambia `simularApi` por lo que pide tu pantalla. Copia los `page.route` de su prueba e2e; sus fixtures ya pasan el Zod generado.
3. Abre la pantalla en el estado más completo (con datos, con un error visible si se puede) y espera a que cargue antes de `revisar`.
4. Corre `bun x playwright test e2e/accesibilidad-<área>.spec.ts`. Corrige y repite hasta que pase en los dos temas y en teléfono.

**Lo que ya se encontró y cómo se resolvió** (por si te sale lo mismo):

| Regla de axe | Qué era | Arreglo |
| --- | --- | --- |
| `label-content-name-mismatch` | Un `aria-label` distinto al texto visible (el logotipo del encabezado) | Quitar el `aria-label` y agregar el texto extra con `<span className="sr-only">` |
| `list` | Un `<div>` directo dentro de `<ul>` (el mapa del pie de página) | Que sea `<li>` |
| `label-content-name-mismatch` | Lo mismo en el logotipo de la barra del personal (`BarraPersonal.tsx`) | Igual: sin `aria-label` y con `<span className="sr-only">, ir a la bandeja</span>` |
| `color-contrast` | En tema oscuro, la sección activa del menú del personal (`MenuPersonal.tsx`) usaba `text-primary` sobre `bg-secondary` | `aria-[current=page]:text-secondary-foreground`: en claro es el mismo guinda; en oscuro, casi blanco |
| `scrollable-region-focusable` | Tabla que en el teléfono se desplaza de lado y no se alcanza con el teclado | `<Table contenedor={{ tabIndex: 0, role: 'region', 'aria-label': '…', className: 'rounded-md outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50' }}>` (ejemplo en `TablaRecibos.tsx`) |

- **Encabezado y pie de página** ya pasan: si axe marca algo ahí, es nuevo.
- **El contraste de los dos temas** ya pasó en estas pantallas. Si marca contraste en la tuya, revisa que uses tokens de `theme.css` y no colores sueltos.
- **El lienzo del mapa** se excluye con `.exclude('.maplibregl-canvas')`: es una imagen y lo nombra su región.

**Cómo comprobarlo.** Tu prueba pasa en local y en el CI. Cuando todas las áreas tengan la suya, quien cierre la última marca la casilla del `PLAN.md`.
