import { expect, test } from '@playwright/test'

const CURP = 'PEGA900101MVZRRN09'
const tramites = Array.from({ length: 20 }, (_, i) => ({
  folio: `CAT-2026-${String(901 + i).padStart(6, '0')}`,
  tipo: 'cedula',
  estado: 'en_revision',
  titular: 'DEMO CIU',
  fecha_solicitud: '2026-12-09T09:00:00Z',
  fecha_limite: '2026-12-31',
  dias_habiles: 10,
}))
const tramite = tramites[17]
const bandeja = '/personal/bandeja'
const detalle = `${bandeja}/${tramite.folio}`

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos'],
  } }))
  await page.route('**/api/v1/tramites?*', (r) => r.fulfill({ json: { elementos: tramites, total: 60 } }))
  await page.route(`**/api/v1/tramites/${tramite.folio}`, (r) => r.fulfill({ json: {
    ...tramite, direccion: 'Calle Prueba 12', eventos: [], requisitos: [],
  } }))
  await page.route(`**/api/v1/tramites/${tramite.folio}/caso`, (r) => r.fulfill({ json: {
    asignado: null, mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [],
  } }))
  await page.route(`**/api/v1/tramites/${tramite.folio}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
})

test('#605 · Regresar recupera el desplazamiento, los filtros y la página', async ({ page }) => {
  await page.goto(`${bandeja}?pagina=2&estado=en_revision&tipo=cedula&persona=${CURP}`)
  const lista = page.url()
  const fila = page.getByRole('link', { name: tramite.folio })
  await fila.evaluate((enlace) => enlace.scrollIntoView({ block: 'center', behavior: 'instant' }))
  const posicion = await page.evaluate(() => window.scrollY)
  expect(posicion).toBeGreaterThan(0)

  await fila.click()
  await expect(page).toHaveURL(detalle)
  await page.locator('#contenido').getByRole('link', { name: 'Regresar', exact: true }).click()

  await expect(page).toHaveURL(lista)
  await expect(page.getByLabel('Estado', { exact: true })).toHaveText('En revisión')
  await expect(page.getByLabel('Trámite', { exact: true })).toHaveText('Cédula catastral')
  await expect(page.getByLabel('CURP o RFC')).toHaveValue(CURP)
  await expect(page.getByText('Página 2 de 3')).toBeVisible()
  await expect.poll(() => page.evaluate((y) => Math.abs(window.scrollY - y), posicion)).toBeLessThanOrEqual(1)
})

test('#605 · una entrada desde un enlace externo vuelve a la bandeja', async ({ page }) => {
  const origen = 'https://ejemplo.test/'
  await page.route(origen, (r) => r.fulfill({ contentType: 'text/html', body: '<title>Referencia externa</title>' }))
  await page.goto(origen)
  await page.goto(detalle)

  await page.locator('#contenido').getByRole('link', { name: 'Bandeja de trámites', exact: true }).click()
  await expect(page).toHaveURL(bandeja)
  await expect(page.getByText('Página 1 de 3')).toBeVisible()
})
