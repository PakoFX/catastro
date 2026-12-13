import { expect, test, type Page } from '@playwright/test'

// #719 · RF-47: el visor en un teléfono acostado (844×390) y en tema oscuro; #773 (punto 4): ni el aviso ni el botón
// de Ayuda tapan los créditos del mapa. API simulada (page.route), sin base.

const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:ver:todos'] }

type Caja = { x: number; y: number; width: number; height: number }
const encima = (a: Caja, b: Caja) => a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height

async function abrir(page: Page, tema: 'claro' | 'oscuro', ancho = 844, alto = 390) {
  await page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)
  await page.setViewportSize({ width: ancho, height: alto })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route(/\/api\/v1\/predios(?:\?|$)/, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto('/personal/visor-catastral')
  await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible()
}

test('#719 · a 844×390 la página no se desplaza y el panel se ve completo a la izquierda', async ({ page }) => {
  await abrir(page, 'claro')
  // Antes la página medía 622 px: el menú lateral salía desde 768 px y el panel empezaba en y=336.
  expect(await page.evaluate(() => document.documentElement.scrollHeight)).toBeLessThanOrEqual(390)
  await expect(page.getByRole('navigation', { name: 'Secciones' })).toHaveCSS('width', '844px')
  const panel = (await page.locator('section[aria-labelledby="titulo-visor"]').boundingBox())!
  const mapa = (await page.locator('main').boundingBox())!
  expect(panel.y).toBeGreaterThanOrEqual(mapa.y)
  expect(panel.y + panel.height).toBeLessThanOrEqual(mapa.y + mapa.height)
  expect(panel.width).toBeLessThan(844 / 2)
  // «Ocultar» se ve y el botón de Ayuda no lo tapa.
  const ocultar = page.getByRole('button', { name: 'Ocultar' })
  await expect(ocultar).toBeInViewport()
  const a = (await ocultar.boundingBox())!
  const b = (await page.getByRole('link', { name: 'Ayuda' }).boundingBox())!
  expect(encima(a, b)).toBe(false)
})

test('#719 · en tema oscuro los controles del mapa toman los colores del tema', async ({ page }) => {
  await abrir(page, 'oscuro')
  const grupo = page.locator('.maplibregl-ctrl-group').first()
  await expect(grupo).toBeVisible()
  const fondo = await grupo.evaluate((n) => getComputedStyle(n).backgroundColor)
  expect(fondo).not.toBe('rgb(255, 255, 255)')
  const creditos = await page.locator('.maplibregl-ctrl-attrib').first().evaluate((n) => getComputedStyle(n).backgroundColor)
  expect(creditos).not.toMatch(/^rgba?\(255, 255, 255/)
  // El fondo activo se distingue del otro: colores distintos de fondo y de texto.
  const plano = page.getByRole('button', { name: 'Plano' })
  const satelital = page.getByRole('button', { name: 'Satelital' })
  await expect(plano).toHaveAttribute('aria-pressed', 'true')
  const estilo = (l: typeof plano) => l.evaluate((n) => [getComputedStyle(n).backgroundColor, getComputedStyle(n).color].join(' | '))
  expect(await estilo(plano)).not.toBe(await estilo(satelital))
})

for (const [ancho, alto] of [[1280, 800], [980, 650], [390, 844]] as const) {
  test(`#773 · a ${ancho} px ni el aviso de inclinar ni la Ayuda tapan los créditos del mapa`, async ({ page }) => {
    await abrir(page, 'claro', ancho, alto)
    const creditos = page.locator('.maplibregl-ctrl-attrib').first()
    await expect(creditos).toBeVisible()
    const c = (await creditos.boundingBox())!
    const ayuda = (await page.getByRole('link', { name: 'Ayuda' }).boundingBox())!
    expect(encima(c, ayuda)).toBe(false)
    const leyenda = page.getByRole('list', { name: 'Simbología del mapa' })
    await expect(leyenda).toBeVisible()
    for (const item of await leyenda.getByRole('listitem').all()) {
      expect(encima((await item.boundingBox())!, ayuda)).toBe(false)
    }
    const aviso = page.getByText('Inclina el mapa para ver los volúmenes', { exact: false })
    if (await aviso.isVisible()) expect(encima(c, (await aviso.boundingBox())!)).toBe(false)
  })
}
