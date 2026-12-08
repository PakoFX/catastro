import { expect, test, type Page } from '@playwright/test'

// RF-MAP-07 · El botón 3D inclina y regresa la cámara. El volumen se pide como tesela MVT al inclinar.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios'] }
const CATEGORIAS = ['casa', 'edificio', 'comercio', 'industria', 'publico', 'obra', 'baldio'] as const
const [LON, LAT] = [-94.4706, 18.1447]
const M_LAT = 9.04e-6 // grados por metro
const M_LON = 9.5e-6

/** Cuadrícula de 8 × 5 lotes de 12 × 20 m, cada uno con su categoría, niveles y variante. */
function lotes() {
  const features = []
  for (let fila = 0; fila < 5; fila++) {
    for (let col = 0; col < 8; col++) {
      const i = fila * 8 + col
      const categoria = CATEGORIAS[i % CATEGORIAS.length]
      const [x0, y0] = [LON + col * 13 * M_LON, LAT + fila * 22 * M_LAT]
      const [x1, y1] = [x0 + 12 * M_LON, y0 + 20 * M_LAT]
      features.push({
        type: 'Feature',
        id: `01a1d405-582f-7a5c-aa4b-0cc1dec0${String(i).padStart(4, '0')}`,
        geometry: { type: 'MultiPolygon', coordinates: [[[[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0]]]] },
        properties: {
          clave: null,
          uso: 'habitacional',
          categoria,
          niveles: categoria === 'baldio' ? 0 : categoria === 'edificio' ? 6 + (i % 5) : 1 + (i % 3),
          variante: i % 4,
        },
        bbox: [x0, y0, x1, y1],
      })
    }
  }
  return { type: 'FeatureCollection', features, bbox: [LON, LAT, LON + 8 * 13 * M_LON, LAT + 5 * 22 * M_LAT] }
}

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: lotes() }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('https://server.arcgisonline.com/**', (r) => r.fulfill({ status: 204 }))
}

test('RF-MAP-07 · el botón 3D pide las teselas y permite volver a vista desde arriba', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  const boton = page.getByRole('button', { name: 'Vista 3D' })
  await expect(boton).toBeEnabled()
  await expect(boton).toHaveAttribute('aria-pressed', 'false')

  const tesela = page.waitForRequest(/\/api\/v1\/tiles\/predios\/(?:1[6-9]|20)\/\d+\/\d+\.mvt\?fondo=(?:plano|satelital)$/)
  await boton.click()
  await expect(boton).toHaveAttribute('aria-pressed', 'true')
  await tesela
  const satelital = page.getByRole('button', { name: 'Satelital' })
  await satelital.click()
  await expect(satelital).toHaveAttribute('aria-pressed', 'true')
  await expect(boton).toHaveAttribute('aria-pressed', 'true')
  await boton.click()
  await expect(boton).toHaveAttribute('aria-pressed', 'false')
})
