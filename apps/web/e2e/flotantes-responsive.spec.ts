import { expect, test, type Locator, type Page } from '@playwright/test'

// #649: en teléfono y tableta, el botón de Ayuda, los créditos del mapa y el aviso del editor tapaban contenido.

test.beforeEach(({ browserName: _ }, info) => {
  if (info.project.name === 'telefono') test.slow()
})

const anillo = [[-94.4587, 18.1451], [-94.4586, 18.1451], [-94.4586, 18.145], [-94.4587, 18.145]]
const orden = {
  id: 42,
  estado: 'abierta',
  tipo: 'alta',
  tramite_folio: 'CAT-2026-000119',
  titular: 'DEMO CIU',
  colonia: null,
  abierta_en: '2026-11-13T09:00:00Z',
  editor: 'Demo Editor',
  abierta_por: 3,
  editor_id: 5,
  observaciones: null,
  domicilio: 'Calle Prueba 12',
  caja_colonia: null,
  predios: [{ uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d', rol: 'resultado', clave: null, estado: 'en_tramite', superficie_m2: '200.00', contorno: [] }],
  lotes: [anillo],
  validacion: null,
}
const lote = { valida: true, area_m2: '198.40', dentro_municipio: true, manzana: null, traslape: null }
const valida = { ...lote, referencia_m2: '200.00', problema: null, dentro_origen: null, cuadra: null, lotes: [lote] }

async function abrirEditor(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:trazar:ot'] },
  }))
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: orden }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({ json: valida }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route(/\/api\/v1\/tramites\/[^/]+$/, (r) => r.fulfill({ status: 404, json: { status: 404, title: 'No existe' } }))
  await page.goto('/personal/ordenes/42')
  // El editor carga MapLibre y Terra Draw; con varias pruebas en paralelo tarda más de 5 s en aparecer.
  await expect(page.getByRole('heading', { name: 'OT-2026-0042' })).toBeVisible({ timeout: 15_000 })
}

const caja = async (l: Locator) => (await l.boundingBox())!
const seEncima = (a: { x: number; y: number; width: number; height: number }, b: typeof a) =>
  a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height

for (const ancho of [360, 768, 1280]) {
  test(`#649 · a ${ancho} px el aviso del editor no queda debajo de Plano/Satelital ni de los botones de acercar`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 800 })
    await abrirEditor(page)
    // La validación (sin manzana) llega después: la cabecera pasa de «Sin manzana todavía» a decir que el trazo no cae en una.
    const aviso = page.getByText('El trazo no cae dentro de una manzana')
    await expect(aviso).toBeVisible()
    const fondo = await caja(page.getByRole('group', { name: 'Fondo del mapa' }))
    const acercar = await caja(page.getByRole('button', { name: 'Zoom in' }))
    const herramientas = await caja(page.getByRole('group', { name: 'Herramientas de trazo' }))
    const tarjeta = await caja(aviso.locator('xpath=..'))
    for (const control of [fondo, acercar]) {
      expect(seEncima(tarjeta, control)).toBe(false)
      expect(seEncima(herramientas, control)).toBe(false)
    }
    expect(seEncima(fondo, acercar)).toBe(false)
  })
}

test('#649 · en un mapa angosto los créditos empiezan plegados y la «i» los abre', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await abrirEditor(page)
  const creditos = page.locator('.maplibregl-ctrl-attrib')
  await expect(creditos).toHaveClass(/maplibregl-compact/)
  await expect(creditos).not.toHaveClass(/maplibregl-compact-show/)
  await creditos.locator('.maplibregl-ctrl-attrib-button').click()
  await expect(creditos).toHaveClass(/maplibregl-compact-show/)
})

test('#649 · la tabla de vértices se desliza de lado sin bajar hasta su fondo', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await abrirEditor(page)
  const quitar = page.getByRole('button', { name: /^Quitar el vértice 1/ })
  const tabla = page.getByRole('region').filter({ has: quitar })
  // Un solo contenedor con scroll: al deslizarlo de lado aparece la columna de quitar en la primera fila.
  const { ancho, visible } = await tabla.evaluate((n) => ({ ancho: n.scrollWidth, visible: n.clientWidth }))
  expect(ancho).toBeGreaterThan(visible)
  await tabla.scrollIntoViewIfNeeded()
  await expect(quitar).not.toBeInViewport()
  await tabla.evaluate((n) => n.scrollTo({ left: n.scrollWidth }))
  await expect(quitar).toBeInViewport()
  await expect(page.getByRole('textbox', { name: /^Longitud del vértice 1/ })).toBeInViewport()
})

test('#649 · en teléfono Ayuda es un círculo de 48 px y deja ver lo último del backoffice', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await abrirEditor(page)
  const ayuda = page.getByRole('link', { name: 'Ayuda', exact: true })
  const acceso = page.getByRole('button', { name: 'Accesibilidad', exact: true })
  const boton = await caja(ayuda)
  expect(Math.round(boton.width)).toBe(48)
  expect(Math.round(boton.height)).toBe(48)
  await page.mouse.wheel(0, 10_000)
  const ultimo = page.getByText('El trámite no tiene documentos.')
  await expect(ultimo).toBeInViewport()
  expect(seEncima(await caja(ultimo), await caja(ayuda))).toBe(false)
  const pie = page.getByText('PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL')
  expect(seEncima(await caja(pie), await caja(ayuda))).toBe(false)
  expect(seEncima(await caja(ultimo), await caja(acceso))).toBe(false)
  expect(seEncima(await caja(pie), await caja(acceso))).toBe(false)
})

test('#649 · desde 640 px Ayuda conserva su texto fuera del backoffice', async ({ page }) => {
  await page.setViewportSize({ width: 768, height: 900 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  await expect(page.getByRole('button', { name: '¿Te ayudo?' })).toContainText('¿Te ayudo?')
})

test('#686 · en el backoffice Ayuda es un círculo de 48 px también a 1280 px', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 })
  await abrirEditor(page)
  const boton = await caja(page.getByRole('link', { name: 'Ayuda', exact: true }))
  expect(Math.round(boton.width)).toBe(48)
  expect(Math.round(boton.height)).toBe(48)
})
