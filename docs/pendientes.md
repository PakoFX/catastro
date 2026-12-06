# Pendientes del equipo

Fallas y tareas abiertas que alguien encontró y que **le tocan a otra persona o área**. Cada IA lee este archivo al empezar (`AGENTS.md`, «Antes de empezar a trabajar»). Si una tarea es de tu área, tómala.

**Cómo se usa:**
- **Tomar una tarea:** pon tu nombre en **Quién la toma**, en el mismo PR donde la arreglas o en uno chico antes.
- **Al terminar:** borra la tarea de aquí en el PR que la arregla. El registro de cambios ya guarda qué se hizo.
- **Algo nuevo que no es tuyo:** agrégalo con el mismo formato: dónde, síntoma exacto, causa comprobada (no supuesta), cómo arreglarlo y cómo comprobarlo.

Lo más nuevo va arriba.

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
