import { expect, test, type Page } from '@playwright/test'

// #650: un 404 o 403 no ofrece «Reintentar», el pago de un folio que no existe no se queda en esqueleto y un doble
// clic en «Solicitar cédula catastral» no pide dos trámites.

const ciudadano = {
  rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'pago:pagar:propios'],
}
const problema = (status: number, title: string) => ({
  status, contentType: 'application/problem+json', json: { type: 'error-prueba', status, title },
})

async function comoCiudadano(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
}

for (const [status, titulo] of [[404, 'No encontramos lo que buscas'], [403, 'No tienes acceso a este trámite']] as const) {
  test(`#650 · un expediente con ${status} avisa sin «Reintentar»`, async ({ page }) => {
    await comoCiudadano(page)
    await page.route('**/api/v1/tramites/CAT-2026-999999', (r) => r.fulfill(problema(status, titulo)))
    await page.goto('/mis-tramites/CAT-2026-999999')
    await expect(page.getByRole('alert').filter({ hasText: titulo })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Reintentar' })).toHaveCount(0)
  })

  test(`#650 · el pago de un trámite con ${status} muestra el aviso en vez de esqueletos`, async ({ page }) => {
    await comoCiudadano(page)
    await page.route('**/api/v1/tramites/CAT-2026-999999', (r) => r.fulfill(problema(status, titulo)))
    await page.goto('/mis-tramites/CAT-2026-999999/pago')
    await expect(page.getByRole('alert').filter({ hasText: titulo })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Reintentar' })).toHaveCount(0)
    await expect(page.getByRole('list', { name: 'Avance del trámite' })).toHaveCount(0)
    await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Expediente' })).toBeVisible()
  })
}

test('#650 · un error del servidor en el pago deja reintentar y luego muestra los pasos', async ({ page }) => {
  await comoCiudadano(page)
  let falla = true
  await page.route('**/api/v1/tramites/CAT-2026-000005', (r) => r.fulfill(falla
    ? problema(500, 'Error al consultar')
    : { json: { folio: 'CAT-2026-000005', tipo: 'cedula', estado: 'en_revision', titular: 'Ana', fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-01T10:00:00-06:00', eventos: [], requisitos: [] } }))
  await page.goto('/mis-tramites/CAT-2026-000005/pago')
  await expect(page.getByRole('alert').filter({ hasText: 'Error al consultar' })).toBeVisible()
  falla = false
  await page.getByRole('button', { name: 'Reintentar' }).click()
  await expect(page.getByRole('list', { name: 'Avance del trámite' })).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'todavía no está listo para pagarse' })).toBeVisible()
})

test('#762 · un trámite cancelado no dice que falta revisar los documentos', async ({ page }) => {
  await comoCiudadano(page)
  await page.route('**/api/v1/tramites/CAT-2026-000007', (r) => r.fulfill({ json: { folio: 'CAT-2026-000007', tipo: 'cedula', estado: 'cancelado', titular: 'Ana', fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-01T10:00:00-06:00', eventos: [], requisitos: [] } }))
  await page.goto('/mis-tramites/CAT-2026-000007/pago')
  await expect(page.getByRole('status').filter({ hasText: 'Este trámite está «cancelado»: ya no hay nada que pagar.' })).toBeVisible()
  await expect(page.getByText('todavía no está listo para pagarse')).toHaveCount(0)
})

const PREDIO = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const predio = {
  uuid: PREDIO, clave: '0104000010100100700001', colonia: 'Centro', calle_frente: 'Hidalgo', numero_postal: '12',
  estado: 'activo', superficie_m2: '100.00', al_corriente: true, propio: true, cedula_folio: null, cedula_vence: null,
}

test('#650 · un doble clic en «Solicitar cédula catastral» pide un solo trámite y el botón espera la respuesta', async ({ page }) => {
  await comoCiudadano(page)
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/vinculaciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${PREDIO}`, (r) => r.fulfill({
    json: {
      ...predio, codigo_postal: '96400', exento: false, manzana: '001', region: '001', saldo_predial: '0.00',
      superficie_calc_m2: '100.00', tipo_predio: 'urbano', tipo_registro: 'escritura', titular: 'DEMO CIU',
      uso: 'habitacional', valor_autorizado: true, valor_suelo_m2: '1500.00', zona: '01',
    },
  }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  let solicitudes = 0
  let responder = () => {}
  const respuesta = new Promise<void>((listo) => { responder = listo })
  await page.route('**/api/v1/tramites', async (r) => {
    if (r.request().method() !== 'POST') return r.fallback()
    solicitudes += 1
    await respuesta
    await r.fulfill(problema(409, 'Ya hay un trámite igual en curso'))
  })

  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await page.getByRole('link', { name: 'Trámites del predio' }).click()
  const cedula = page.getByRole('button', { name: 'Solicitar cédula catastral' })
  await cedula.dblclick()
  await expect(cedula).toBeDisabled()
  await page.waitForTimeout(300)
  expect(solicitudes).toBe(1)
  responder()
  await expect(cedula).toBeEnabled()
  expect(solicitudes).toBe(1)
})
