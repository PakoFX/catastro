import { expect, test } from '@playwright/test'

const expediente = '/mis-tramites/CAT-2026-000005'
const rutas = [
  [expediente, '**/api/v1/tramites/CAT-2026-000005'],
  [expediente + '/pago', '**/api/v1/tramites/CAT-2026-000005'],
  ['/recibos', '**/api/v1/predios/mios'],
  ['/identidad', '**/api/v1/cuentas/identidad'],
] as const

for (const [ruta, endpoint] of rutas) {
  test(`KAT-6: ${ruta} muestra 404 y 500 con reintento`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
      json: {
        rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false,
        permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'pago:pagar:propios'],
      },
    }))
    await page.route('**/api/v1/tarifas/vigentes', (peticion) => peticion.fulfill({ json: { elementos: [], total: 0 } }))
    let status = 404
    await page.route(endpoint, (peticion) => peticion.fulfill({
      status,
      contentType: 'application/problem+json',
      json: { type: 'error-prueba', status, title: status === 404 ? 'Consulta no encontrada' : 'Error al consultar' },
    }))
    await page.goto(ruta)
    const aviso = page.getByRole('alert').filter({ hasText: 'Consulta no encontrada' })
    await expect(aviso).toBeVisible()
    status = 500
    await page.getByRole('button', { name: 'Reintentar', exact: true }).click()
    await expect(page.getByRole('alert').filter({ hasText: 'Error al consultar' })).toBeVisible()
    await expect(aviso).toHaveCount(0)
  })
}
