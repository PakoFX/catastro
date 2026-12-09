# Tareas de Diony

**Módulos:**
- **Trámites (RF-TRA):** cédula y constancia de no adeudo, con folio, plazos, seguimiento, cancelación y correos.
- **Documentos y validación (RF-DOC):** expediente, requisitos y revisión de la INE.
- **Backend:** `Dominio/Tramites`.
- **Pantallas:** `_publico/mis-tramites` y `components/tramites`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

**Revisión general:** se hizo el 2026-12-08, leyendo el código contra la ERS. Fue una lectura estática: confirma cada falla con una prueba antes de arreglarla.

**Estado de los requisitos según esa revisión:**

| Estado | Requisitos |
| --- | --- |
| Hechos | RF-TRA-01, 04, 05, 07, 08, 09, 11, 12 y 13; RF-DOC-01, 05 y 07 |
| Parciales | RF-TRA-02, 03, 06 y 10; RF-DOC-02 y 04 |
| Faltan | RF-DOC-03 (QR de la INE) y RF-DOC-06 (cotejo del titular) |

---

## Abiertas

### DIO-1. La constancia de no adeudo se cobra antes de comprobar el adeudo, y solo revisa 3 años

- [ ] **Prioridad:** alta · **Requisito:** RF-TRA-02
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- Al aprobar el expediente ya se puede pagar (`Dominio/Tramites/Servicio.cs:229`).
- El adeudo se revisa hasta la firma (`Servicio.cs:301`).
- La consulta de `Infra/Postgres/Emision.cs:108` solo mira `ejercicio > año - 3`. La prescripción es de 30 bimestres, 5 años (`db/migrations/0048_predial_prescrito.sql:11`), así que un adeudo del cuarto o quinto año no se ve.

**Qué hacer.**
- Comprobar el adeudo con la misma regla de 30 bimestres antes de abrir la orden de pago.
- Volver a comprobarlo al firmar.

**Cómo comprobarlo.** Prueba de integración: un predio con adeudo de hace 4 años no puede pedir ni pagar la constancia; uno al corriente sí.

### DIO-2. Falta emitir el acuse firmado del trámite

- [ ] **Prioridad:** alta · **Requisito:** RF-TRA-03
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- Se genera el folio y se encola el correo de recepción (`Infra/Postgres/Tramites.cs:68`, `Correos.cs:196`).
- El esquema ya tiene lugar para el acuse (`db/migrations/0001_schema.sql:446`).
- No hay emisión, descarga ni prueba del acuse.

**Qué hacer.**
- Encolar la emisión del acuse en `auditoria.cola_trabajo`, firmarlo y guardarlo.
- Ofrecer la descarga en el detalle del trámite.

**Cómo comprobarlo.** Un reintento deja un solo acuse, su QR verifica la firma y otra cuenta no lo puede descargar.

### DIO-3. El avalúo no aplica el demérito de las construcciones

- [ ] **Prioridad:** alta · **Requisito:** RF-TRA-06
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `Infra/Postgres/Emision.cs:85` multiplica el área por el valor de la tipología.
- Solo se cargan los coeficientes del terreno (`Catastro.Core/Tramites/Emision.cs:38`).

**Qué hacer.** Llevar los factores de la construcción (estado de conservación y edad) al cálculo de Core, y usar el mismo resultado en la captura y en el PDF.

**Cómo comprobarlo.** Prueba unitaria: dos construcciones de igual área y tipología con distinto demérito dan valores distintos.

### DIO-4. No se coteja el titular de la escritura con el del trámite

- [ ] **Prioridad:** alta · **Requisito:** RF-DOC-06
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El trámite guarda su titular (`Servicio.cs:39`), pero la revisión acepta un dictamen genérico (`TramitesModulo.cs:156`, `Infra/Postgres/Documentos.cs:101`).

**Qué hacer.** Agregar el cotejo explícito del titular a la revisión del documento de propiedad y no dejar aprobar si no coincide.

**Cómo comprobarlo.** Con expedientes sintéticos: el que coincide se aprueba y el que no coincide se bloquea con el motivo.

### DIO-5. Los adjuntos no vencen ni el trámite vence por falta de respuesta

- [ ] **Prioridad:** media · **Requisito:** RF-DOC-02, RF-TRA-04
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** Core define las transiciones (`Catastro.Core/Tramites/Documentos.cs:132` y `Tramites.cs:126`), pero nada las ejecuta. Toda carga va a revisión manual (`Servicio.cs:134`).

**Qué hacer.** Guardar la vigencia del adjunto y programar en la cola de trabajos su vencimiento, y el del trámite en observaciones a los 15 días hábiles, con aviso (ERS §8).

**Cómo comprobarlo.** Prueba de integración con el reloj adelantado: un adjunto vencido pide reemplazo y un caso sin respuesta vence con su correo.

### DIO-6. Una carga fallida deja el archivo huérfano en el almacenamiento

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** El archivo se sube antes de la segunda validación y del `INSERT` (`Servicio.cs:108` y `:125`).

**Qué hacer.** Registrar primero la intención de carga y limpiar el archivo si la operación falla.

**Cómo comprobarlo.** Una prueba que fuerce el fallo después de subir no deja objetos sin fila.

### DIO-7. El plazo deja de contar los días inhábiles después de 45 días naturales

- [ ] **Prioridad:** baja · **Requisito:** RF-TRA-04
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `Servicio.cs:36` consulta el calendario solo en una ventana de 45 días (`Catastro.Core/Tramites/Tramites.cs:239`).

**Qué hacer.** Consultar el calendario por tramos hasta completar los 15 días hábiles.

**Cómo comprobarlo.** Prueba unitaria con un periodo vacacional largo: el plazo cae en el día hábil correcto.

### DIO-8. Parte de la INE en la validación de identidad (con César)

- [ ] **Prioridad:** alta · **Requisito:** RF-DOC-03
- **Encontrado:** 2026-12-08
- **Quién la toma:** —

**Qué hay hoy.** Ver **CES-1**: la tarea de RENAPO es de César, y la lectura del QR de la INE y la consulta de la Lista Nominal son de Diony. El catálogo ya declara el documento `ine` (`db/migrations/0010_tramites.sql:55`) y la carga va a revisión manual (`Servicio.cs:136`).

**Qué hacer.** Seguir los pasos de CES-1 para la INE: adaptador con su doble para pruebas, lectura del QR y resultado en la revisión del documento.

**Cómo comprobarlo.** Como se indica en CES-1.

---

## Reportado por otros

### DIO-9. El expediente pide subir el «Último recibo de predial pagado», aunque el sistema ya lo consulta

- [ ] **Prioridad:** media · antes tarea 17 de `pendientes.md`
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

## Hechas

Nada todavía.
