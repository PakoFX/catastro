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
| 2 | «¿Línea del tiempo necesitará modificación?» | **Sí**: no dice quién hizo cada paso | 6 |
| 3 | «Los dos botones de trámites llevan al mismo sitio, ¿está bien?» | **Hecho** (#127 y #128, Eve): cada «Iniciar trámite» lleva a Mis predios con su trámite ya elegido; respuesta al profe: «sí, a propósito: primero eliges el predio» | — |
| 4 | «Registrar qué gestor valida cada uno de los trámites» | Ya se guarda; no se muestra | 6 |
| 5 | «Agregar qué se está cobrando al momento del pago, impuestos, etc.» | Hay conceptos y total; faltan subtotal e impuestos | 8 |
| 6 | «Bastante morenista: quitar en el inicio, donde dice tus predios, el color» | En curso en la rama `front` (Kat), sin PR | 9 |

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

**Cómo comprobarlo.** Con `PASARELA_COMPLETAR=1` y sin llaves, el ciudadano paga una cédula con SPEI y el trámite pasa solo de «Por pagar» a «Por autorizar», con su recibo. Sin la variable, todo sigue igual que hoy.

---

## 9. Quitar el vino de la portada y subir la rama `front` (punto 6 del profe)

- **Área:** 1, portal y pantallas (Kat).
- **Encontrado:** 2026-12-06, revisando los puntos del profe.
- **Quién la toma:** Kat.

**Qué pasa.** En `develop`, la portada (`apps/web/src/components/inicio/Portada.tsx`) sigue siendo una franja `bg-table-header` (vino, en tema claro) con «Ir a mis predios» o «Crear cuenta». El encabezado (`marco/Encabezado.tsx`) usa el mismo fondo. La rama `origin/front` ya rediseña la portada con foto (`coatzacoalcos-aereo.jpg`) y nuevos tokens en `theme.css`. Va adelantada, pero **no tiene PR** y no se puede fusionar como está.

**`front` choca con `develop`** (comprobado con `git merge-tree`):

| Archivo | Por qué |
| --- | --- |
| `apps/web/src/components/marco/Encabezado.tsx` | #123 corrigió su accesibilidad: el enlace del logotipo ya no lleva `aria-label`, sino `<span className="sr-only">Ir al inicio:</span>`. Conserva ese arreglo en tu diseño. |
| `apps/web/src/components/marco/Marco.tsx` | Cambió en `develop` después de que saliste. |
| `apps/web/src/routes/_publico/mis-predios.tsx` | **Ya no existe**: Mis predios se movió a `apps/web/src/routes/_mapa/mis-predios.tsx` (mapa a pantalla completa). Pasa tus cambios a ese archivo; es de Eve en la lógica, así que avísale. |
| `apps/web/src/components/inicio/TarjetaTramite.tsx` y `apps/web/src/routes/_publico/index.tsx` | #128 (Eve, con tu tarea 7) hizo que cada «Iniciar trámite» lleve su `tipo`: `search={{ tipo }}` con sesión y `volver: '/mis-predios?tipo=…'` sin ella, más el texto oculto « de cédula catastral» para lectores de pantalla. Tu rediseño con selección por radio ya manda `tipo`; conserva las dos rutas (con y sin sesión) y deja pasando las pruebas de `e2e/iniciar-tramite.spec.ts` que buscan `Iniciar trámite de constancia de no adeudo` (si cambias el texto, cambia la prueba). |
| `docs/registro-cambios.md` | Se quedan las dos entradas, la tuya arriba. |

**Cómo arreglarlo:**
1. `git switch -c feature/portada-sin-vino origin/develop` y pasar los commits de `front` con `git cherry-pick 5705cfc 4053e4c`. Resuelve los choques de arriba. La rama `front` tiene un merge commit, y «Rebase and merge» no lo acepta.
2. Revisa que la portada ya no tenga el bloque vino donde dice «mis predios», en los dos temas.
3. Corre `bun x playwright test e2e/accesibilidad-predios.spec.ts e2e/iniciar-tramite.spec.ts`. El encabezado y el pie deben seguir sin fallas de axe.
4. Abre el PR a `develop` y cierra la rama `front` cuando entre.

**Cómo comprobarlo.** En http://localhost:5173, sin sesión y con sesión de ciudadano, la portada no tiene la franja vino. El CI sale en verde.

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

## 6. La línea del tiempo del trámite no dice quién validó cada paso (puntos 2 y 4 del profe)

- **Área:** 6, atención del personal (Miguel): registrar y mostrar al gestor. 5, trámites del ciudadano (Diony): la línea del tiempo.
- **Encontrado:** 2026-12-06, revisando los puntos del profe.
- **Quién la toma:** Miguel, la API y el contrato. La línea del tiempo en la web sigue libre para Diony.

**Qué hay (comprobado):**
- **La base ya guarda quién hizo cada cosa:**
  - `tramites.tramite_evento.usuario_id`: quién movió cada estado (`NULL` = el sistema).
  - `tramites.tramite.atendido_por`: el gestor del caso.
  - `tramites.tramite.autorizado_por`: el director.
  - `tramites.documento_revision.revisado_por`: quién aprobó o rechazó cada documento (RF-DOC-07).
  - La bitácora (`auditoria.bitacora`) también lo registra.
- **Lo único que se ve hoy** es el revisor de cada documento: `DocumentoRevision.revisor`, en `RevisionesDocumento.tsx`.
- **La línea del tiempo** (`apps/web/src/components/tramites/Historial.tsx`) solo muestra estado, fecha y motivo, porque el contrato `EventoTramite` (`de`, `a`, `creado_en`, `motivo`) no trae quién.
- **El detalle del trámite** tampoco trae el gestor ni el director.

**Cómo arreglarlo:**
1. **Contrato:** agrega a `EventoTramite` un campo `quien` (texto o `null`) y, en el detalle del trámite para el personal, `gestor` y `director` (nombre o `null`). Después, `make openapi`.
2. **API** (Miguel):
   - En la consulta de los eventos, haz `LEFT JOIN seguridad.usuario` por `usuario_id`.
   - Para el **personal**, el nombre de la persona. Para el **ciudadano**, decide con tu persona. Lo más simple y privado es mostrarle solo el rol («Gestor», «Director», «Sistema»).
   - Prueba de autorización por rol: el ciudadano no ve nombres del personal, si así se decide.
3. **Web** (Diony):
   - En `Historial.tsx`, un renglón «por <quien>» debajo de la fecha, siempre presente («—» si no hay), para que no brinque.
   - En la ficha del trámite del personal, «Gestor: …» y «Autorizó: …».
4. **e2e:** fixture con `quien` y `sinBrincos` al cargar.

**Cómo comprobarlo.** En un trámite emitido, la línea del tiempo dice quién tomó el caso, quién aprobó los documentos y qué director autorizó. Eso responde los puntos 2 y 4 del profe.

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

**Qué falta.** La casilla del `PLAN.md` «Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas» sigue abierta. Solo están cubiertas Mis predios y Recibos del predial (`apps/web/e2e/accesibilidad-predios.spec.ts`). Faltan, por lo menos:
- **Público:** portada (`/`), ingreso, registro, recuperar contraseña, verificar documento (`/verificar` y `/v/$uuid`), ayuda, privacidad, términos y accesibilidad.
- **Ciudadano:** Mis trámites, iniciar trámite y pago (la pantalla de pago necesita antes la tarea 1).
- **Personal:** bandejas del Gestor y del Director, cobros, emisión, estadísticas, visor municipal y editor de trazos.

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
| `scrollable-region-focusable` | Tabla que en el teléfono se desplaza de lado y no se alcanza con el teclado | `<Table contenedor={{ tabIndex: 0, role: 'region', 'aria-label': '…', className: 'rounded-md outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50' }}>` (ejemplo en `TablaRecibos.tsx`) |

- **Encabezado y pie de página** ya pasan: si axe marca algo ahí, es nuevo.
- **El contraste de los dos temas** ya pasó en estas pantallas. Si marca contraste en la tuya, revisa que uses tokens de `theme.css` y no colores sueltos.
- **El lienzo del mapa** se excluye con `.exclude('.maplibregl-canvas')`: es una imagen y lo nombra su región.

**Cómo comprobarlo.** Tu prueba pasa en local y en el CI. Cuando todas las áreas tengan la suya, quien cierre la última marca la casilla del `PLAN.md`.

---

## 4. Pasar a producción la prescripción del predial y su refresco (Pako)

- **Área:** releases (solo Pako, ver `AGENTS.md` → «Producción»).
- **Encontrado:** 2026-12-06.
- **Quién la toma:** Pako.

**Qué hay en `develop` y no en `main`:**
- #121: la prescripción del predial a 5 años (RF-PAG-09, RF-40), con la migración **0048**.
- #122: el refresco del adeudo al empezar cada bimestre, con la migración **0049**.
- #123: la accesibilidad de predios.

**Al liberar:**
- La 0048 rehace `padron.mv_adeudo_predio` y las vistas `v_predio_ficha` y `v_mis_predios`. En la base local, con 184 mil predios, corrió sin errores.
- La 0049 agenda el primer `refrescar_adeudos` para el 1 de enero a las 00:05 (hora de Coatzacoalcos).

**Para el equipo:** quien baje `develop` corre `make migrar` (0048 y 0049) y `bun install` en `apps/web` (llegó `@axe-core/playwright`).
