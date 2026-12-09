import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// Mis predios con el mapa a pantalla completa: el mapa llena todo bajo el encabezado y el panel (lista, ficha y
// acciones) flota encima; a la izquierda en escritorio, abajo en el teléfono. API simulada (page.route).

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const mio = (uuid: string, clave: string, calle: string) => ({
  uuid,
  clave,
  colonia: 'Centro',
  calle_frente: calle,
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
})
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const B = '01a1d405-582f-7a5c-aa4b-0cc1dec0070b'
const ficha = (uuid: string, calle: string) => ({
  ...mio(uuid, '0104000010100100700001', calle),
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '0.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
})

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [mio(A, '0104000010100100700001', 'Hidalgo'), mio(B, '0104000010100100700002', 'Juárez')] }),
  )
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha(A, 'Hidalgo') }))
  await page.route(`**/api/v1/predios/${B}`, (r) => r.fulfill({ json: ficha(B, 'Juárez') }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

const mapa = (page: Page) => page.getByRole('region', { name: /Mapa de tus predios/ })
const panel = (page: Page) => page.getByRole('region', { name: 'Mis predios' })

test('RF-MAP-04 · el mapa llena la pantalla bajo el encabezado, sin pie de página, y el panel flota encima', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })

  const ventana = page.viewportSize()!
  const m = (await mapa(page).boundingBox())!
  expect(m.x).toBe(0)
  expect(Math.round(m.width)).toBe(ventana.width)
  expect(Math.round(m.y + m.height)).toBe(ventana.height)
  await expect(page.getByRole('contentinfo')).toHaveCount(0)
  const ayuda = page.getByRole('link', { name: 'Ayuda', exact: true })
  await expect(ayuda).toHaveAttribute('href', '/ayuda')
  await ayuda.click({ trial: true })
  await page.getByRole('button', { name: 'Plano', exact: true }).click({ trial: true })

  // El panel queda dentro del mapa (encima), no a un lado.
  const p = (await panel(page).boundingBox())!
  expect(p.y).toBeGreaterThanOrEqual(m.y)
  expect(p.y + p.height).toBeLessThanOrEqual(m.y + m.height + 0.5)
  await page.getByRole('button', { name: 'Ocultar panel de Mis predios' }).click()
  await expect(page.getByRole('combobox', { name: 'Predio', exact: true })).toBeHidden()
  await expect(mapa(page)).toBeVisible()
  await page.getByRole('button', { name: 'Mostrar panel de Mis predios' }).click()
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Vincular predio' })).toBeHidden()
  await page.getByText('Agregar predios', { exact: true }).click()
  await expect(page.getByRole('button', { name: 'Vincular predio' })).toBeVisible()
})

test('RF-MAP-04 · elegir otro predio cambia la ficha sin mover el mapa ni el panel', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })

  await sinBrincos(page, { mapa: mapa(page), panel: panel(page) }, async () => {
    const selector = page.getByRole('combobox', { name: 'Predio', exact: true })
    await selector.click()
    await page.getByRole('option', { name: /Juárez 12/ }).click()
    await expect(page.getByRole('heading', { name: 'Juárez 12', level: 2 })).toBeVisible()
  })
})

test('RF-TRA · Mis predios muestra solo el trámite elegido y lo conserva al cambiar de predio', async ({ page }) => {
  await simularApi(page)
  const cedula = page.getByRole('button', { name: 'Solicitar cédula catastral' })
  const constancia = page.getByRole('button', { name: 'Constancia de no adeudo' })

  // Sin tipo: la cédula es la principal y no hay aviso.
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText(/Servicio elegido/)).toHaveCount(0)
  await expect(cedula).toBeHidden()
  await page.getByRole('tab', { name: 'Trámites' }).click()
  await expect(cedula).toHaveAttribute('data-variant', 'default')
  await expect(constancia).toHaveAttribute('data-variant', 'outline')

  // Desde la ficha de constancia, solo se puede continuar con esa solicitud.
  await page.goto('/mis-predios?tipo=no_adeudo')
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible()
  await expect(constancia).toBeHidden()
  const selector = page.getByRole('combobox', { name: 'Predio', exact: true })
  await selector.click()
  await page.getByRole('option', { name: /Hidalgo 12/ }).click()
  await expect(page.getByRole('tab', { name: 'Trámites' })).toHaveCount(0)
  await expect(constancia).toHaveAttribute('data-variant', 'default')
  await expect(cedula).toHaveCount(0)
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('button')).toHaveCount(1)
  await expect(acciones.getByRole('link')).toHaveCount(0)

  // Elegir otro predio conserva el trámite elegido.
  await selector.click()
  await page.getByRole('option', { name: /Juárez 12/ }).click()
  await expect(selector).toContainText('Juárez 12')
  await expect(page).toHaveURL(/tipo=no_adeudo/)
  await expect(constancia).toHaveAttribute('data-variant', 'default')

  // Un tipo que no existe se ignora.
  await page.goto('/mis-predios?tipo=otro')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText(/Servicio elegido/)).toHaveCount(0)
})
