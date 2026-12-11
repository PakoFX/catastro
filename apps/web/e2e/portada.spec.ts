import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

test('Ayuda está en un botón fijo fuera del encabezado', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) => ruta.fulfill({ status: 503 }))
  await page.goto('/')

  const ayuda = page.getByRole('link', { name: 'Ayuda', exact: true })
  await expect(page.getByRole('banner').getByRole('link', { name: 'Ayuda', exact: true })).toHaveCount(0)
  await expect(ayuda).toHaveCSS('position', 'fixed')
  await ayuda.click()
  await expect(page).toHaveURL((url) => url.pathname === '/ayuda')
  await expect(ayuda).toHaveCount(0)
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
  await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) => ruta.fulfill({ status: 503 }))
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.goto('/')

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(fichas.getByRole('heading', { level: 2, name: 'Trámites en línea' })).toBeVisible()
  const arriba = await Promise.all(
    ['Cédula catastral', 'Constancia de no adeudo', 'Recibos del predial'].map(async (nombre) =>
      (await fichas.getByRole('article').filter({ hasText: nombre }).boundingBox())!.y),
  )
  expect(new Set(arriba).size).toBe(1)
  const revisarContraste = () => new AxeBuilder({ page }).include('article').withRules(['color-contrast']).analyze()
  expect((await revisarContraste()).violations).toEqual([])
  await page.getByRole('button', { name: 'Tema oscuro' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  expect((await revisarContraste()).violations).toEqual([])
})

test('las seis fichas de servicios se leen y enlazan desde la portada', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('**/api/v1/tarifas/vigentes', (ruta) => ruta.fulfill({ json: { elementos: [], total: 0 } }))
  // #636: los documentos de la ficha salen del catálogo.
  await page.route('**/api/v1/tramites/requisitos?*', (ruta) =>
    ruta.fulfill({ json: [{ nombre: 'Croquis de localización', obligatorio: true, condicion: null, para: null }] }))
  await page.goto('/')

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Inicio', exact: true })).toHaveAttribute('aria-current', 'page')
  await expect(fichas.getByRole('article')).toHaveCount(6)
  for (const [nombre, destino] of [
    ['Cédula catastral', 'cedula'],
    ['Constancia de no adeudo', 'no_adeudo'],
    ['Recibos del predial', 'recibos'],
    ['Fusión de predios', 'fusion'],
    ['Subdivisión de predio', 'subdivision'],
    ['Baja de predio', 'baja'],
  ]) {
    await expect(fichas.getByRole('link', { name: `ver más... sobre ${nombre}` })).toHaveAttribute('href', `/servicios/${destino}`)
  }
  await expect(fichas.getByRole('link', { name: /^ver más/ })).toHaveCount(6)
  await expect(fichas.getByRole('radio')).toHaveCount(0)
  await expect(fichas.getByRole('link', { name: /Iniciar trámite/i })).toHaveCount(0)
  expect(await fichas.evaluate((elemento) => elemento.scrollWidth <= elemento.clientWidth)).toBe(true)
  await fichas.getByRole('link', { name: 'ver más... sobre Fusión de predios' }).click()
  await expect(page.getByRole('heading', { name: 'Fusión de predios', level: 1 })).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'Croquis' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Solicitar trámite' })).toHaveAttribute('href', '/mis-predios?tipo=fusion')
})

test('la fecha y el clima de Coatzacoalcos aparecen encima de la portada', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-08T03:00:00Z'))
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('**/api/v1/tarifas/vigentes', (ruta) => ruta.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) =>
    ruta.fulfill({ json: { current: { temperature_2m: 27.4, weather_code: 95, is_day: 0 } } }))
  await page.goto('/')

  const fecha = page.locator('time[datetime="2026-12-07"]')
  await expect(fecha).toHaveText('lunes 7 de diciembre de 2026')
  await expect(fecha).toBeInViewport({ ratio: 1 })
  await expect(page.getByText('27 °C · Tormenta')).toBeInViewport({ ratio: 1 })
  expect(await fecha.evaluate((elemento) => {
    const portada = document.querySelector('[aria-labelledby="portada-titulo"]')
    return portada !== null && elemento.getBoundingClientRect().bottom <= portada.getBoundingClientRect().top
  })).toBe(true)
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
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
  await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) => ruta.fulfill({ status: 503 }))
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
