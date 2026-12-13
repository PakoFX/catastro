import { expect, test } from '@playwright/test'
import { datosCuenta } from './datos-cuenta'

const expediente = '/mis-tramites/CAT-2026-000005'
const rutas = [
  [expediente, '**/api/v1/tramites/CAT-2026-000005'],
  [expediente + '/pago', '**/api/v1/tramites/CAT-2026-000005'],
  ['/recibos', '**/api/v1/predios/mios'],
  ['/identidad', '**/api/v1/cuentas/identidad'],
] as const

for (const [ruta, endpoint] of rutas) {
  test(`KAT-6: ${ruta} muestra 500 con reintento y 404 sin reintento`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
      json: {
        rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false,
        permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'pago:pagar:propios'],
      },
    }))
    await page.route('**/api/v1/tarifas/vigentes', (peticion) => peticion.fulfill({ json: { elementos: [], total: 0 } }))
    // RF-CTA-16: con la identidad validada se ve la pantalla; la de /identidad la reemplaza abajo con su error.
    await page.route('**/api/v1/cuentas/identidad', (peticion) =>
      peticion.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [], datos: datosCuenta } }))
    let status = 500
    await page.route(endpoint, (peticion) => peticion.fulfill({
      status,
      contentType: 'application/problem+json',
      json: { type: 'error-prueba', status, title: status === 404 ? 'Consulta no encontrada' : 'Error al consultar' },
    }))
    await page.goto(ruta)
    const falla = page.getByRole('alert').filter({ hasText: 'Error al consultar' })
    await expect(falla).toBeVisible()
    // #650: un 404 no cambia al repetir la consulta: después del reintento ya no se ofrece otro.
    status = 404
    await page.getByRole('button', { name: 'Reintentar', exact: true }).click()
    await expect(page.getByRole('alert').filter({ hasText: 'Consulta no encontrada' })).toBeVisible()
    await expect(falla).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Reintentar', exact: true })).toHaveCount(0)
  })
}
