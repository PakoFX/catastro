import { expect, test } from '@playwright/test'

// Visor municipal a pantalla completa: el mapa llena todo el <main> del personal (bajo la barra y junto al menú)
// y el panel de búsqueda y ficha flota encima. API simulada; las teselas responden vacío.

const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:ver:todos'] }

test('RF-MAP · el mapa del visor llena el área de contenido y el panel flota encima', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral')
  await expect(page.getByRole('heading', { name: 'Visor Cartográfico Municipal' })).toBeVisible({ timeout: 15_000 })

  const main = await page.locator('main#contenido').boundingBox()
  const mapa = await page.getByRole('region', { name: 'Mapa Catastral Municipal' }).boundingBox()
  const panel = await page.locator('section[aria-labelledby="titulo-visor"]').boundingBox()
  expect(main && mapa && panel).toBeTruthy()
  // El mapa ocupa todo el <main> (sin el margen de las demás pantallas) y el <main> llega al fondo de la ventana.
  expect(Math.abs(mapa!.x - main!.x)).toBeLessThan(2)
  expect(Math.abs(mapa!.y - main!.y)).toBeLessThan(2)
  expect(Math.abs(mapa!.width - main!.width)).toBeLessThan(2)
  expect(Math.abs(mapa!.height - main!.height)).toBeLessThan(2)
  const alto = page.viewportSize()!.height
  expect(main!.y + main!.height).toBeGreaterThan(alto - 80) // solo queda abajo la franja de «PROTOTIPO ACADÉMICO»
  // El panel queda dentro del mapa, encima.
  expect(panel!.x).toBeGreaterThanOrEqual(mapa!.x)
  expect(panel!.y + panel!.height).toBeLessThanOrEqual(mapa!.y + mapa!.height + 1)
  await page.screenshot({ path: `test-results/visor-${test.info().project.name}.png` })

  // Plegado: queda solo el título y el mapa se ve completo; desplegar regresa la búsqueda.
  const plegar = page.getByRole('button', { name: 'Ocultar panel del visor' })
  await expect(plegar).toHaveAttribute('aria-expanded', 'true')
  await plegar.click()
  await expect(page.getByRole('searchbox')).toBeHidden()
  const plegado = await page.locator('section[aria-labelledby="titulo-visor"]').boundingBox()
  expect(plegado!.height).toBeLessThan(panel!.height / 2)
  await page.screenshot({ path: `test-results/visor-plegado-${test.info().project.name}.png` })
  await page.getByRole('button', { name: 'Mostrar panel del visor' }).click()
  await expect(page.getByRole('searchbox')).toBeVisible()
})

test('RF-MAP · el visor va hasta el predio que llega en la URL', async ({ page }) => {
  const uuid = '01a25477-ea37-74a1-aab2-6ff5d23c89ec'
  const zooms: number[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => {
    const z = Number(/tiles\/(?:[a-z]+\/)?(\d+)\//.exec(r.request().url())?.[1])
    if (!Number.isNaN(z)) zooms.push(z)
    return r.fulfill({ status: 204 })
  })
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route(`**/api/v1/predios/${uuid}`, (r) => r.fulfill({ status: 404, json: { status: 404, title: 'No existe' } }))
  await page.route(`**/api/v1/predios/${uuid}/geometria`, (r) =>
    r.fulfill({
      json: {
        type: 'Feature',
        id: uuid,
        bbox: [-94.4321, 18.1371, -94.4316, 18.1375],
        geometry: { type: 'MultiPolygon', coordinates: [] },
        properties: { clave: null, uso: 'habitacional', categoria: 'casa', niveles: 1, variante: 0 },
      },
    }),
  )
  await page.goto(`/personal/visor-catastral?predio=${uuid}`)
  // Las teselas de lotes solo se piden a nivel de calle: si llegan, el mapa se acercó al predio.
  await expect.poll(() => Math.max(0, ...zooms), { timeout: 15_000 }).toBeGreaterThanOrEqual(17)
})
