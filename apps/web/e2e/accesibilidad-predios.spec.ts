import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// Accesibilidad de las pantallas de predios (WCAG 2.1 AA con axe) en los dos temas: Mis predios con su ficha y
// Recibos del predial con un bimestre de cada estado. API simulada (page.route).

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const B = '01a1d405-582f-7a5c-aa4b-0cc1dec0070b'
const mio = (uuid: string, clave: string, calle: string, alCorriente: boolean) => ({
  uuid,
  clave,
  colonia: 'Centro',
  calle_frente: calle,
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: alCorriente,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
})
const ficha = {
  ...mio(A, '0104000010100100700001', 'Hidalgo', false),
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '1379.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
}
const recibo = (b: number, estado: string) => ({
  clave: ficha.clave,
  periodo_inicio: `2026-${String(2 * b - 1).padStart(2, '0')}-01`,
  periodo_fin: `2026-${String(2 * b).padStart(2, '0')}-28`,
  fecha_emision: `2026-${String(2 * b - 1).padStart(2, '0')}-01`,
  fecha_limite: `2026-${String(2 * b).padStart(2, '0')}-28`,
  importe: '689.50',
  estado,
  pagado_en: estado === 'pagado' ? `2026-${String(2 * b - 1).padStart(2, '0')}-15` : null,
})
const recibos = [recibo(6, 'pendiente'), recibo(5, 'vencido'), recibo(4, 'pagado'), recibo(3, 'prescrito')]

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [mio(A, ficha.clave, 'Hidalgo', false), mio(B, '0104000010100100700002', 'Juárez', true)] }),
  )
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route(`**/api/v1/predios/${A}/historial`, (r) =>
    r.fulfill({
      json: {
        duenos: [{ nombre: 'DEMO CIU', porcentaje: '100.00', desde: '2024-05-01', hasta: null, folio: 'CAT-2024-000123' }],
        movimientos: [
          { tipo: 'cambio_propietario', estado: 'emitido', rol: 'objeto', solicitado_en: '2024-04-01T16:00:00Z', resuelto_en: '2024-05-01T18:00:00Z', folio: null },
        ],
      },
    }),
  )
  await page.route(`**/api/v1/predios/${A}/recibos?**`, (r) => r.fulfill({ json: { elementos: recibos, total: recibos.length } }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  // #913: «Mis predios» y «Recibos» solo se ven con la identidad confirmada.
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [] } }),
  )
}

/** Pone el tema antes de que cargue la app, como lo deja la barra de accesibilidad. */
const conTema = (page: Page, tema: 'claro' | 'oscuro') =>
  page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)

/** WCAG 2.1 A y AA. El lienzo del mapa (MapLibre) es una imagen: su texto alternativo lo da su región. */
async function revisar(page: Page) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).exclude('.maplibregl-canvas').analyze()
  const resumen = r.violations.map((v) => `${v.id}: ${v.help}\n  ${v.nodes.map((n) => n.target.join(' ')).join('\n  ')}`)
  expect(resumen, resumen.join('\n')).toEqual([])
}

for (const tema of ['claro', 'oscuro'] as const) {
  test(`Accesibilidad · Mis predios con la vista de historial abierta, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto('/mis-predios')
    await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
    await page.getByRole('tab', { name: 'Historial', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Historial del predio' }).getByText('Cambio de propietario')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Recibos del predial con cada estado, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto('/recibos')
    await expect(page.getByText('Prescrito')).toBeVisible({ timeout: 15_000 })
    await revisar(page)
  })

  test(`Accesibilidad · Portada (encabezado y hero), tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.route('**/api/v1/tarifas/vigentes', (r) =>
      r.fulfill({
        json: {
          elementos: [
            { tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
            { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '200.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
          ],
          total: 2,
        },
      }),
    )
    await page.goto('/')
    const hero = page.locator('section[aria-labelledby="portada-titulo"]')
    await expect(hero).toBeVisible({ timeout: 15_000 })
    const colores = await page.evaluate(() => {
      const header = document.querySelector('header')!
      const h = document.querySelector('section[aria-labelledby="portada-titulo"]')!
      return {
        esOscuro: document.documentElement.classList.contains('dark'),
        headerBg: getComputedStyle(header).backgroundColor,
        heroBg: getComputedStyle(h).backgroundColor,
      }
    })
    if (tema === 'oscuro') {
      expect(colores.esOscuro).toBe(true)
      expect(colores.headerBg).not.toBe('rgb(255, 255, 255)')
      expect(colores.heroBg).not.toBe('rgb(97, 18, 50)')
    }
    await revisar(page)
  })
}

test('KAT-5: Mis predios se recupera de un error de lista', async ({ page }, info) => {
  await page.setViewportSize({ width: info.project.name === 'telefono' ? 360 : 1280, height: 800 })
  await simularApi(page)
  let recuperada = false
  await page.route('**/api/v1/predios/mios', (peticion) => recuperada
    ? peticion.fulfill({ json: [mio(A, ficha.clave, 'Hidalgo', false)] })
    : peticion.fulfill({ status: 500 }))
  await page.goto('/mis-predios')
  await expect(page.getByRole('alert').filter({ hasText: 'No se pudo cargar la lista de predios.' })).toBeVisible({ timeout: 15_000 }) // dos reintentos antes del error
  recuperada = true
  await page.getByRole('button', { name: 'Reintentar', exact: true }).click()
  await expect(page.getByRole('combobox', { name: 'Predio' })).toBeVisible()
  await expect(page.getByText('No se pudo cargar la lista de predios.')).toHaveCount(0)
})
test('KAT-5: una persona moral puede abrir Seguimiento en una pantalla angosta', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await simularApi(page)
  await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
    json: { ...ciudadano, rol: 'MOR', permisos: [...ciudadano.permisos, 'predio:ver:instrumento'] },
  }))
  await page.goto('/mis-predios')
  const seguimiento = page.getByRole('tab', { name: 'Seguimiento' })
  await seguimiento.click()
  await expect(seguimiento).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('tabpanel', { name: 'Seguimiento' })).toBeVisible()
})

test('KAT-14: el contenedor de recibos recibe foco y se desplaza con las flechas', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 800 })
  await simularApi(page)
  await page.goto('/recibos')
  const contenedor = page.getByRole('region', { name: 'Recibos del predial', exact: true })
  await expect(contenedor.getByRole('table', { name: 'Recibos del predial' })).toBeVisible()
  await page.getByRole('combobox', { name: 'Vivienda o lote' }).focus()
  const enlaces = await page.locator('main').locator('button, a[href], [tabindex="0"]').count()
  for (let i = 0; i < enlaces; i++) {
    await page.keyboard.press('Tab')
    if (await contenedor.evaluate((nodo) => nodo === document.activeElement)) break
  }
  await expect(contenedor).toBeFocused()
  await page.keyboard.press('ArrowRight')
  await expect.poll(() => contenedor.evaluate((nodo) => nodo.scrollLeft)).toBeGreaterThan(0)
  expect((await new AxeBuilder({ page }).include('[data-slot="table-container"]').withRules(['scrollable-region-focusable']).analyze()).violations).toEqual([])
})
