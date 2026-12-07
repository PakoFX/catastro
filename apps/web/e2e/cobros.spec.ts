import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// RF-COB-01 · el Gestor propone y el Director decide antes de que alguien trace. API simulada.
const FOLIO = 'CAT-2026-000777'
const detalle = {
  folio: FOLIO,
  tipo: 'alta',
  estado: 'en_revision',
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  eventos: [{ de: 'recibido', a: 'en_revision', motivo: null, creado_en: '2026-11-13T10:00:00Z' }],
  requisitos: [],
}
const tarifas = [
  { tarifa_id: 11, concepto: 'Plano catastral', monto: '500.00' },
  { tarifa_id: 12, concepto: 'Plano: cada 100 m² adicionales', monto: '50.00' },
]
const propuesta = { estado: 'por_autorizar', monto: '650.00', conceptos: [{ descripcion: 'Plano catastral', monto: '500.00' }], observaciones: null }

async function simular(page: Page, rol: string, permisos: string[], inicial: object) {
  const envios: unknown[] = []
  let cobros = inicial
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', ...permisos] } }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/cobros**`, (r) => {
    if (r.request().method() === 'POST') {
      envios.push(r.request().postDataJSON())
      cobros = { listo: false, tarifas, propuesta: r.request().url().endsWith('/decision') ? { ...propuesta, estado: 'pendiente' } : propuesta }
    }
    return r.fulfill({ json: cobros })
  })
  return envios
}

test('RF-COB-01 · el Gestor propone cantidades y queda en espera del Director', async ({ page }) => {
  const envios = await simular(page, 'GES', ['cobro:proponer:todos'], { listo: true, tarifas, propuesta: null })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByLabel(/Plano catastral/).fill('1')
  await page.getByLabel(/cada 100 m²/).fill('3')
  const titulo = page.getByRole('heading', { name: 'Cobros' })
  await sinBrincos(page, { titulo }, async () => {
    await page.getByRole('button', { name: 'Proponer cobros' }).click()
    await expect(page.getByText('En espera del Director · $650.00')).toBeVisible()
  })
  expect(envios).toEqual([{ renglones: [{ tarifa_id: 11, cantidad: 1 }, { tarifa_id: 12, cantidad: 3 }] }])
  await expect(page.getByRole('button', { name: 'Autorizar' })).toHaveCount(0)
})

test('RF-COB-01 · el Director autoriza y devolver exige motivo', async ({ page }) => {
  const envios = await simular(page, 'DIR', ['cobro:autorizar:todos'], { listo: false, tarifas, propuesta })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Devolver' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Devolver' }).click()
  await expect(page.getByRole('dialog').getByText(/al menos 5 caracteres/)).toBeVisible()
  expect(envios).toEqual([])
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Autorizados; falta el pago · $650.00')).toBeVisible()
  expect(envios).toEqual([{ decision: 'autoriza' }])
})
