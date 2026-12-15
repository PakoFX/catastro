import { expect, test, type Page } from '@playwright/test'

// #1074: el encabezado, con la lupa, se queda arriba al bajar en una página larga. API simulada.
const ciudadano = { rol: 'CIU', nombre: 'Demo Ciu', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] }

async function abrir(page: Page) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto('/privacidad')
}

test('#1074 · la lupa sigue a la mano al bajar y el encabezado no tapa lo que recibe el foco', async ({ page }) => {
  await abrir(page)
  const encabezado = page.getByRole('banner')
  const lupa = encabezado.getByRole('button', { name: 'Buscar', exact: true })
  await expect(lupa).toBeVisible()
  await page.mouse.wheel(0, 3000)
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(500)
  await expect(lupa).toBeInViewport({ ratio: 1 })
  expect(Math.round((await encabezado.boundingBox())!.y)).toBe(0)
  // En teléfono el encabezado no ocupa más de una sexta parte de la pantalla... y de alto razonable en escritorio.
  const alto = (await encabezado.boundingBox())!.height
  expect(alto).toBeLessThanOrEqual(Math.max(page.viewportSize()!.height / 6, 130))
  await lupa.click()
  await expect(page.getByRole('dialog', { name: 'Buscar en el portal' })).toBeVisible()
})

test('#1074 · un enlace a una sección no la deja escondida bajo el encabezado', async ({ page }) => {
  await abrir(page)
  await expect(page.getByRole('banner')).toBeVisible()
  // Lo que se lleva a la vista (anclas, «saltar al contenido») se detiene debajo del encabezado fijo.
  const margen = await page.evaluate(() => parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop))
  expect(margen).toBeGreaterThanOrEqual((await page.getByRole('banner').boundingBox())!.height)
})
