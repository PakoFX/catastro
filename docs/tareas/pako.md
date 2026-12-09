# Tareas de Pako

**Módulos:**
- **Mapa (RF-MAP):** mapa del ciudadano, visor del personal, 3D, buscador y teselas.
- **Editor cartográfico (RF-EDI).**
- **Valores (RF-VAL).**
- **Estadísticas (RF-EST).**
- **Despliegue, servidor, respaldos y pruebas de carga.**

Además, Pako hace los releases a `main`.
- **Backend:** `Dominio/Predios` (teselas), `Dominio/Ordenes` (editor), `Dominio/Catalogos/Valores.cs` y `Dominio/Estadisticas`.
- **Pantallas:** `_mapa`, `personal/{visor-catastral,ordenes,valores,estadisticas}`. Lo visual es de Kat.

**Cómo se usa:** skill `catastro-tareas`.

---

## Abiertas

### PAK-1. Estadísticas solo de cobertura de servicios: faltan adeudo, recaudación y trámites

- [ ] **Prioridad:** alta · **Requisito:** RF-EST
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- El módulo debe mostrar adeudo, recaudación y trámites, también sobre el mapa.
- `Dominio/Estadisticas` solo tiene `/estadisticas/servicios` (tablero, CSV y PDF) sobre `cartografia.mv_servicios_predio`, que es cobertura de servicios por colonia y calle (`Infra/Postgres/Estadisticas.cs:42`).
- No hay indicadores de predial adeudado o cobrado ni de trámites por estado y tipo.

**Qué hacer.**
1. Vista o consultas de:
   - adeudo del predial por colonia y zona, con `padron.historial_predial` y la regla de 30 bimestres;
   - recaudación por mes y método, con los pagos confirmados;
   - trámites por tipo, estado y tiempo de atención.
2. Endpoints bajo `/estadisticas`, con su contrato en `openapi.json`.
3. Pestañas en `personal/estadisticas`, con un mapa coroplético de adeudo por colonia.
4. CSV y PDF, igual que los de servicios.

**Cómo comprobarlo.** Pruebas de integración con datos sintéticos: los totales cuadran con una suma directa en SQL. Con `dir@` se ven las tres vistas y el mapa.

### PAK-2. Visor catastral: la ficha no recibe el dato de la cédula (con KAT-10)

- [ ] **Prioridad:** alta · **Requisito:** RF-MAP-06
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** `routes/personal/visor-catastral.tsx:153` llama a `<FichaPredio ficha={…} />` sin `fila`. Por eso `components/predios/FichaPredio.tsx:44-51` siempre dice «Este predio aún no tiene cédula catastral». Comprobado.

**Qué hacer.** Que la ficha del visor traiga el folio y la vigencia de la cédula vigente, o pasarlos como `fila`. La parte visual va con Kat (KAT-10).

**Cómo comprobarlo.** En el visor, un predio con cédula emitida muestra su folio y su vigencia.

### PAK-3. Corrida de estrés sobre staging y resultados documentados (Fase 10)

- [ ] **Prioridad:** media
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.**
- `tests/k6/resultados/` solo tiene corridas `local-humo` del 7 de diciembre.
- En `PLAN.md`, la Fase 10 sigue abierta.

**Qué hacer.**
- Correr `make estres PERFIL=carga`, `estres` y `pico` con `AMBIENTE=staging`.
- Guardar los JSON y anotar p95, errores y cuellos de botella en `docs/`.

**Cómo comprobarlo.** Los umbrales de `tests/k6/catastro.js` pasan y el resumen queda enlazado desde el PLAN.

### PAK-4. Revisar a fondo mapa, editor y valores contra la ERS

- [ ] **Prioridad:** media · **Requisito:** RF-MAP, RF-EDI, RF-VAL
- **Encontrado:** 2026-12-08, revisión general
- **Quién la toma:** —

**Qué hay hoy.** La revisión general solo confirmó que existen:
- la importación de KML y CSV (`components/editor/DialogoImportarTrazo.tsx`, RF-EDI-06);
- las propuestas y decisiones de valores (`Dominio/Catalogos/Valores.cs:84-90`, RF-VAL-01).

No se revisó requisito por requisito, como en los otros módulos.

**Qué hacer.** Revisar RF-MAP-01 a 07, RF-EDI-01 a 06 y RF-VAL-01 (endpoint, regla, pantalla y prueba) y anotar aquí lo que falte.

**Cómo comprobarlo.** Cada requisito queda marcado como hecho, o con su tarea en este archivo.

---

## Reportado por otros

Nada por ahora.

---

## Hechas

Nada todavía.
