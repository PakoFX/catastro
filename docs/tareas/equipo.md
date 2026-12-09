# Tareas de todos

Aquí van las tareas que no son de un solo módulo: documentación, configuración y revisiones que cada quien hace en sus pantallas. Quien la tome pone su nombre. Si una tarea es por área, cada quien anota la parte que hizo.

**Cómo se usa:** skill `catastro-tareas`.

---

## Lo que pidió el profe (diciembre 2026)

Lo que pidió el profe, revisado contra el código el 2026-12-06:

| # | Lo que dijo el profe | Estado | Tarea |
| --- | --- | --- | --- |
| 1 | «Descargar historial de predial y que pueda ser del año pasado» | **Hecho** (#115, Eve): selector de año y CSV en Recibos del predial | — |
| 2 | «¿Línea del tiempo necesitará modificación?» | **Hecho** (Miguel la API, Diony la web): cada paso dice quién lo hizo; el personal ve el nombre y el ciudadano el rol | — |
| 3 | «Los dos botones de trámites llevan al mismo sitio, ¿está bien?» | **Hecho** (#127 y #128, Eve): cada «Iniciar trámite» lleva a Mis predios con su trámite ya elegido; respuesta al profe: «sí, a propósito: primero eliges el predio» | — |
| 4 | «Registrar qué gestor valida cada uno de los trámites» | **Hecho** (Miguel la API, Diony la web): la ficha del personal dice el Gestor y quién autorizó | — |
| 5 | «Agregar qué se está cobrando al momento del pago, impuestos, etc.» | Hay conceptos y total; faltan subtotal e impuestos | JES-7 |
| 6 | «Bastante morenista: quitar en el inicio, donde dice tus predios, el color» | **Hecho** (Kat): fotografía aérea y encabezado blanco en `feature/portada-sin-vino` | — |

---

## Abiertas

### EQ-1. Documentación que quedó vieja con los cinco roles y los BPMN definitivos

- [ ] **Prioridad:** media · antes tarea 11 de `pendientes.md`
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

### EQ-2. `bunx` no existe si bun se instaló con winget (Windows)

- [ ] **Prioridad:** baja · antes tarea 2 de `pendientes.md`
- **Área:** de todos: configuración de la web y documentación.
- **Encontrado:** 2026-12-06, por Evelyn.
- **Quién la toma:** —

**Síntoma.** En Windows, con bun instalado con `winget install Oven-sh.Bun`, `bun run test:e2e` no arranca porque Playwright no puede levantar su Vite: `bunx` no se reconoce como comando.

**Causa (comprobada).** Esa instalación trae `bun.exe` pero no el atajo `bunx`. Lo usan:
- `apps/web/playwright.config.ts`: `command: 'bunx vite --port 5174 --strictPort'`.
- `.github/workflows/ci.yml:86`: `bunx playwright install`. En el CI no falla, porque allá sí existe.

**Cómo arreglarlo.** Usar `bun x …` en lugar de `bunx …`. Es lo mismo y funciona en todas las instalaciones.
- En `playwright.config.ts` ya está (`bun x vite`).
- En `ci.yml` es opcional.
- Si algún documento dice `bunx`, cámbialo también. Para encontrarlos: `git grep -n bunx`.

**Mientras tanto.** Levanta el servidor a mano antes de las pruebas; Playwright lo reutiliza:

```
cd apps/web && bun x vite --port 5174 --strictPort
```

**Cómo comprobarlo.** Con nada corriendo en el 5174, `bun run test:e2e` arranca solo en una PC con bun de winget.

### EQ-3. Revisión de accesibilidad con axe en las demás pantallas (Fase 10)

- [ ] **Prioridad:** media · antes tarea 3 de `pendientes.md`
- **Área:** cada quien, sus pantallas.
- **Encontrado:** 2026-12-06. Las de predios ya están cubiertas (#123).
- **Quién la toma:** una persona por área. Pon aquí tu nombre y tus pantallas.
  - **Pako (área 3), hecho:** visor municipal, editor de trazos, zonas y valores, y estadísticas, en `apps/web/e2e/accesibilidad-mapa.spec.ts`.

**Qué falta.** La casilla del `PLAN.md` «Revisión de accesibilidad (axe en Playwright) y contraste en ambos temas» sigue abierta. Solo están cubiertas Mis predios y Recibos del predial (`apps/web/e2e/accesibilidad-predios.spec.ts`). Faltan, por lo menos:
- **Público:** portada (`/`), ingreso, registro, recuperar contraseña, verificar documento (`/verificar` y `/v/$uuid`), ayuda, privacidad, términos y accesibilidad.
- **Ciudadano:** Mis trámites, iniciar trámite y pago.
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

---

## Hechas

Nada todavía.
