import { tramitesCiudadanos } from '../src/lib/fichas-servicios'
import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

test('Con sesión, la imagen de Inicio se ajusta al contenido de bienvenida', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, nombre: 'Ana', permisos: ['predio:ver:propios'],
  } }))
  await page.goto('/')

  await expect(page.getByRole('contentinfo').locator('a[href^="/servicios/"]')).toHaveCount(8)
  const portada = page.getByRole('region', { name: 'BIENVENIDO, Ana' })
  await expect(portada.getByRole('link', { name: 'Ir a mis predios' })).toBeVisible()
  const borde = (await portada.boundingBox())!
  const boton = (await portada.getByRole('link', { name: 'Ir a mis predios' }).boundingBox())!
  const margen = borde.y + borde.height - (boton.y + boton.height)
  expect(margen).toBeGreaterThanOrEqual(52)
  expect(margen).toBeLessThanOrEqual(84)
})

test('Ayuda está en un botón fijo fuera del encabezado', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/')

  const ayuda = page.getByRole('button', { name: '¿Te ayudo?' })
  await expect(page.getByRole('banner').getByRole('link', { name: 'Ayuda', exact: true })).toHaveCount(0)
  await expect(ayuda).toHaveCSS('position', 'fixed')
  await ayuda.click()
  await page.getByRole('dialog').getByRole('link', { name: 'Preguntas frecuentes' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/ayuda')
  await expect(ayuda).toBeVisible()
  const contacto = page.getByRole('region', { name: '¿Aún tienes dudas sobre tu trámite?' })
  await expect(contacto).toHaveClass(/bg-progress\/5/)
  const buscador = page.getByRole('searchbox', { name: 'Buscar preguntas frecuentes' })
  const filtros = page.getByRole('group', { name: 'Categorías de preguntas' })
  const medidasBuscador = await buscador.boundingBox()
  const medidasFiltros = await filtros.boundingBox()
  expect(medidasBuscador?.x).toBe(medidasFiltros?.x)
  expect(medidasBuscador?.width).toBe(medidasFiltros?.width)
  const correo = contacto.getByRole('link', { name: 'Enviar Correo' })
  const telefono = contacto.getByRole('link', { name: /921 000 0000/ })
  await expect(correo).toBeVisible()
  await expect(telefono).toBeVisible()
  expect((await correo.boundingBox())?.width).toBe((await telefono.boundingBox())?.width)
})

test('las fichas de Inicio son tarjetas legibles en tema claro y oscuro, en una cuadrícula de tres columnas', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.goto('/')

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(fichas.getByRole('heading', { level: 2, name: 'Trámites en línea' })).toBeVisible()
  const arriba = await Promise.all(
    ['Cédula catastral', 'Constancia de no adeudo', 'Pago del predial'].map(async (nombre) =>
      (await fichas.getByRole('article').filter({ hasText: nombre }).boundingBox())!.y),
  )
  expect(new Set(arriba).size).toBe(1)
  const revisarContraste = () => new AxeBuilder({ page }).include('article').withRules(['color-contrast']).analyze()
  expect((await revisarContraste()).violations).toEqual([])
  await page.getByRole('button', { name: 'Tema oscuro' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  expect((await revisarContraste()).violations).toEqual([])
})

test('#920 · portada y pie enlazan los ocho trámites', async ({ page, isMobile }) => {
  if (isMobile) await page.setViewportSize({ width: 360, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('**/api/v1/tarifas/vigentes', (ruta) => ruta.fulfill({ json: { elementos: [], total: 0 } }))
  // #636: los documentos de la ficha salen del catálogo.
  await page.route('**/api/v1/tramites/requisitos?*', (ruta) =>
    ruta.fulfill({ json: [{ nombre: 'Croquis de localización', obligatorio: true, condicion: null, para: null }] }))
  await page.goto('/')

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Inicio', exact: true })).toHaveAttribute('aria-current', 'page')
  const pie = page.getByRole('contentinfo').getByRole('heading', { name: 'Trámites', exact: true }).locator('..')
  expect(tramitesCiudadanos).toHaveLength(8)
  await expect(fichas.getByRole('article')).toHaveCount(8)
  await expect(pie.getByRole('link')).toHaveCount(8)
  for (const tipo of tramitesCiudadanos) {
    const selector = `a[href="/servicios/${tipo}"]`
    await expect(fichas.getByRole('article').locator(selector)).toBeVisible()
    await expect(pie.locator(selector)).toBeVisible()
  }
  await expect(fichas.getByRole('link', { name: 'Consultar recibos del predial' })).toBeVisible()
  await expect(fichas.getByRole('radio')).toHaveCount(0)
  await expect(fichas.getByRole('link', { name: /Iniciar trámite/i })).toHaveCount(0)
  expect(await fichas.evaluate((elemento) => elemento.scrollWidth <= elemento.clientWidth)).toBe(true)
  await fichas.getByRole('link', { name: 'Ver más sobre Fusión de predios' }).click()
  await expect(page.getByRole('heading', { name: 'Fusión de predios', level: 1 })).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'Croquis' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Solicitar trámite' })).toHaveAttribute('href', '/mis-predios/tramites?tipo=fusion')
})

test('Inicio abre directamente en la portada sin fecha ni clima', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/')

  await expect(page.getByRole('heading', { name: 'El Catastro de Coatzacoalcos a tu alcance' })).toBeVisible()
  await expect(page.locator('main time')).toHaveCount(0)
  await expect(page.getByText(/Clima actual|Consultando clima|Clima no disponible/)).toHaveCount(0)
})

test('KAT-1: el codigo del QR escrito en la portada abre el documento', async ({ page }) => {
  const codigo = '01a1d405-582f-7a5c-aa4b-0cc1dec0070d'
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('**/api/v1/verificar/' + codigo, (ruta) => ruta.fulfill({
    json: {
      resultado: 'vigente', tipo: 'recibo_oficial', folio: 'REC-2026-0000001',
      clave: '0104000010100100200006', emitido_en: '2026-11-13T21:39:03Z', vigente_hasta: null,
    },
  }))
  await page.goto('/')
  const campo = page.getByLabel(/Enlace o c.digo del QR/)
  const verificar = page.getByRole('button', { name: 'Verificar', exact: true })
  await campo.fill('REC-2026-0000001')
  await verificar.click()
  await expect(campo).toHaveAttribute('aria-invalid', 'true')
  await campo.fill(`https://catastro.example/v/${codigo}`)
  await verificar.click()
  await expect(page.getByRole('heading', { name: /Documento aut.ntico/ })).toBeVisible()
  await expect(page.getByText('REC-2026-0000001')).toBeVisible()
})

test('KAT-2: Ayuda busca en el texto de las respuestas', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/ayuda')
  const buscar = page.getByRole('searchbox', { name: 'Buscar preguntas frecuentes' })
  await buscar.fill('sin coincidencias 89273')
  await expect(page.getByRole('heading', { name: /No encontramos preguntas/ })).toBeVisible()
  await buscar.fill('SPEI')
  await expect(page.locator('details[data-categoria="pagos"]')).toHaveCount(2)
  await expect(page.locator('details:not([data-categoria="pagos"])')).toHaveCount(0)
  const revisar = () => new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect((await revisar()).violations).toEqual([])
  await page.getByRole('button', { name: 'Tema oscuro' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.evaluate(async () => {
    await new Promise<void>((resolver) => requestAnimationFrame(() => resolver()))
    await Promise.allSettled(document.getAnimations().filter((animacion) =>
      Number.isFinite(animacion.effect?.getComputedTiming().endTime ?? 0),
    ).map((animacion) => animacion.finished))
  })
  expect((await revisar()).violations).toEqual([])
})

test('KAT-15 · el pie lleva a las fichas sin recargar y el tema dice si está activo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/')
  // Si la página se recargara, esta marca se perdería.
  await page.evaluate(() => Object.assign(window, { sinRecargar: true }))

  const pie = page.getByRole('contentinfo')
  await pie.getByRole('link', { name: 'Cédula catastral' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/servicios/cedula')
  await pie.getByRole('link', { name: 'Constancia de no adeudo' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/servicios/no_adeudo')
  expect(await page.evaluate(() => (window as unknown as { sinRecargar?: boolean }).sinRecargar)).toBe(true)

  const tema = page.getByRole('button', { name: 'Tema oscuro' })
  await expect(tema).toHaveAttribute('aria-pressed', 'false')
  await tema.click()
  await expect(tema).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('html')).toHaveClass(/dark/)
})

for (const [tipo, nombre, destino] of [
  ['alta', 'Registrar mi predio', '/mis-predios?accion=alta'],
  ['cambio_propietario', 'Cambiar el propietario', '/mis-predios?accion=compra'],
  ['predial', 'Pagar mi predial', '/recibos'],
] as const) {
  test(`#920 · la ficha de ${tipo} abre su flujo`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
    await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.route('**/api/v1/tramites/requisitos?*', (r) => r.fulfill({ json: [] }))
    await page.goto(`/servicios/${tipo}`)
    await expect(page.getByText(/Necesitas una cuenta con identidad confirmada/)).toBeVisible()
    await expect(page.getByRole('link', { name: nombre, exact: true })).toHaveAttribute('href', destino)
  })
}
