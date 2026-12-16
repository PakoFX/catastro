import { tramitesCiudadanos } from '../src/lib/fichas-servicios'
import { datosCuenta } from './datos-cuenta'
import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

test('#1126 · con sesión, la portada mide lo mismo que sin sesión y no trae botones', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  const sinSesion = (await page.getByRole('region', { name: 'El Catastro de Coatzacoalcos a tu alcance' }).boundingBox())!
  await page.unrouteAll()
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, nombre: 'Ana', permisos: ['predio:ver:propios'],
  } }))
  await page.goto('/')

  await expect(page.getByRole('contentinfo').locator('a[href^="/servicios/"]')).toHaveCount(8)
  const portada = page.getByRole('region', { name: 'BIENVENIDO, Ana' })
  const busqueda = page.getByRole('search', { name: 'Buscar en el portal' })
  const campo = busqueda.getByRole('searchbox')
  await expect(campo).toHaveAttribute('placeholder', '¿Qué quieres hacer hoy, Ana?')
  const hero = (await portada.boundingBox())!
  const barra = (await busqueda.boundingBox())!
  const viewport = page.viewportSize()!
  const margenLateral = viewport.width >= 1024 ? 48 : viewport.width >= 640 ? 32 : 20
  // La búsqueda va abajito, dentro de la foto.
  expect(barra.y).toBeGreaterThan(hero.y)
  expect(hero.y + hero.height - (barra.y + barra.height)).toBeGreaterThanOrEqual(24)
  expect(hero.y + hero.height - (barra.y + barra.height)).toBeLessThanOrEqual(48)
  expect(barra.x).toBe(margenLateral)
  expect(barra.width).toBe(viewport.width - margenLateral * 2)
  const tramites = (await page.getByRole('heading', { name: 'Trámites en línea' }).boundingBox())!
  expect(tramites.y - (barra.y + barra.height)).toBeLessThanOrEqual(96)
  await campo.click()
  expect(await campo.evaluate((elemento) => getComputedStyle(elemento).boxShadow)).not.toContain('oklab(')
  await expect(portada.getByRole('link')).toHaveCount(0)
  // Mide lo mismo; en el teléfono, el título largo de sin sesión puede sumarle un par de píxeles.
  expect(Math.abs(hero.height - sinSesion.height)).toBeLessThanOrEqual(4)

  // Al escribir, los resultados flotan sobre lo de abajo: la foto no crece.
  await campo.fill('cedula')
  await expect(busqueda.getByRole('list', { name: 'Resultados' })).toBeVisible()
  expect((await portada.boundingBox())!.height).toBe(hero.height)
})

test('Ayuda está en un botón fijo fuera del encabezado', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/')

  const ayuda = page.getByRole('button', { name: '¿Te ayudo?' })
  await expect(page.getByRole('banner').getByRole('link', { name: 'Ayuda', exact: true })).toHaveCount(0)
  await expect(ayuda.locator('..')).toHaveCSS('position', 'fixed')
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

test('#982, #1075 · Accesibilidad flota arriba de Ayuda, abre con teclado y conserva las preferencias', async ({ page }, testInfo) => {
  await page.setViewportSize({ width: testInfo.project.name === 'telefono' ? 360 : 1280, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/')

  const acceso = page.getByRole('button', { name: 'Accesibilidad', exact: true })
  const ayuda = page.getByRole('button', { name: '¿Te ayudo?' })
  const opciones = page.getByRole('dialog', { name: 'Accesibilidad' })
  const html = page.locator('html')
  await expect(page.getByRole('banner').getByRole('button', { name: /Accesibilidad|Agrandar texto|Tema oscuro/ })).toHaveCount(0)
  await expect(acceso).toBeInViewport({ ratio: 1 })
  // #1075: en la misma esquina, justo arriba de Ayuda y más chico.
  const caja = (await acceso.boundingBox())!
  const cajaAyuda = (await ayuda.boundingBox())!
  expect(caja.y + caja.height).toBeLessThanOrEqual(cajaAyuda.y)
  expect(cajaAyuda.y - (caja.y + caja.height)).toBeLessThanOrEqual(12)
  expect(Math.round(caja.x + caja.width)).toBe(Math.round(cajaAyuda.x + cajaAyuda.width))
  expect(caja.height).toBeLessThan(cajaAyuda.height)

  await acceso.press('Enter')
  await expect(acceso).toHaveAttribute('aria-expanded', 'true')
  const agrandar = opciones.getByRole('button', { name: 'Agrandar texto' })
  const reducir = opciones.getByRole('button', { name: 'Reducir texto' })
  const normal = opciones.getByRole('button', { name: 'Texto normal' })
  const tema = opciones.getByRole('button', { name: 'Tema oscuro' })
  await expect(agrandar).toBeFocused()
  await expect(reducir).toBeDisabled()
  await agrandar.press('Enter')
  await expect(html).toHaveCSS('font-size', '18px')
  await agrandar.click()
  await expect(html).toHaveCSS('font-size', '20px')
  await reducir.click()
  await expect(html).toHaveCSS('font-size', '18px')
  await tema.click()
  await expect(tema).toHaveAttribute('aria-pressed', 'true')
  await expect(html).toHaveClass(/dark/)
  const { violations } = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
  await page.keyboard.press('Escape')
  await expect(opciones).toHaveCount(0)
  await expect(acceso).toBeFocused()

  await page.reload({ waitUntil: 'domcontentloaded' })
  await expect(html).toHaveCSS('font-size', '18px')
  await expect(html).toHaveClass(/dark/)
  await acceso.click()
  await normal.click()
  await expect(html).toHaveCSS('font-size', '16px')
  await opciones.getByRole('link', { name: 'Declaración de accesibilidad' }).click()
  await expect(page).toHaveURL(/\/accesibilidad$/)
  await expect(opciones).toHaveCount(0)
})

test('las fichas de Inicio son tarjetas legibles en tema claro y oscuro, en una cuadrícula de tres columnas', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.goto('/')

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(fichas.getByRole('heading', { level: 2, name: 'Trámites en línea' })).toBeVisible()
  const arriba = await Promise.all(
    ['Cédula catastral', 'Constancia de no adeudo', 'Pagos del predial'].map(async (nombre) =>
      (await fichas.getByRole('article').filter({ hasText: nombre }).boundingBox())!.y),
  )
  expect(new Set(arriba).size).toBe(1)
  const revisarContraste = () => new AxeBuilder({ page }).include('article').withRules(['color-contrast']).analyze()
  expect((await revisarContraste()).violations).toEqual([])
  await page.getByRole('button', { name: 'Accesibilidad', exact: true }).click()
  await page.getByRole('button', { name: 'Tema oscuro' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.keyboard.press('Escape')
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

  // La portada solo muestra los más solicitados; los ocho están en «Ver todos los trámites».
  const portada = page.getByRole('region', { name: 'Trámites en línea' })
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Inicio', exact: true })).toHaveAttribute('aria-current', 'page')
  await expect(portada.getByRole('article')).toHaveCount(3)
  // #1115: dorado (snd-dorado-700), distinto de los «Iniciar trámite» guinda.
  await expect(portada.getByRole('link', { name: 'Ver todos los trámites' })).toHaveCSS('background-color', 'rgb(132, 102, 35)')
  await portada.getByRole('link', { name: 'Ver todos los trámites' }).click()
  await expect(page).toHaveURL(/\/tramites$/)

  const fichas = page.getByRole('region', { name: 'Trámites en línea' })
  const pie = page.getByRole('contentinfo').getByRole('heading', { name: 'Trámites', exact: true }).locator('..')
  expect(tramitesCiudadanos).toHaveLength(8)
  // Los ocho trámites y, en «Consultas y vinculación», recibos y vincular (#1133).
  // #1133: los ocho trámites y la tarjeta de «Vincular un predio».
  await expect(fichas.getByRole('article')).toHaveCount(9)
  await expect(pie.getByRole('link')).toHaveCount(8)
  for (const tipo of tramitesCiudadanos) {
    const selector = `a[href="/servicios/${tipo}"]`
    await expect(fichas.getByRole('article').locator(selector)).toBeVisible()
    await expect(pie.locator(selector)).toBeVisible()
  }
  await expect(fichas.getByRole('link', { name: 'Consultar recibos del predial' })).toHaveCount(0)
  await expect(fichas.getByRole('article').filter({ hasText: 'Pagos del predial' })).toHaveCount(1)
  await expect(fichas.getByRole('article').filter({ hasText: 'Vincular un predio' }).getByRole('link', { name: 'Vincular un predio', exact: true })).toHaveAttribute('href', '/mis-predios/vincular')
  await expect(fichas.getByRole('link', { name: 'Ver más sobre Vincular un predio' })).toHaveAttribute('href', '/ayuda?pregunta=vincular-predio')
  await expect(fichas.getByRole('radio')).toHaveCount(0)
  // #1073: cada tarjeta lleva su botón para iniciar; sin sesión, la pantalla a la que lleva pide entrar.
  await expect(fichas.getByRole('link', { name: /^Iniciar trámite/ })).toHaveCount(8)
  await expect(fichas.getByRole('link', { name: 'Iniciar trámite de Fusión de predios' })).toHaveAttribute('href', '/mis-predios/tramites?tipo=fusion')
  await expect(fichas.getByRole('link', { name: 'Iniciar trámite de Alta de predio' })).toHaveAttribute('href', '/mis-predios?accion=alta')
  await expect(fichas.getByRole('article').filter({ hasText: 'Baja de predio' })).toContainText('Sin costo')
  await expect(fichas.getByRole('article').filter({ hasText: 'Baja de predio' })).not.toContainText('Importe no disponible')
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
  await page.getByRole('button', { name: 'Accesibilidad', exact: true }).click()
  await page.getByRole('button', { name: 'Tema oscuro' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.keyboard.press('Escape')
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

  await page.getByRole('button', { name: 'Accesibilidad', exact: true }).click()
  const tema = page.getByRole('button', { name: 'Tema oscuro' })
  await expect(tema).toHaveAttribute('aria-pressed', 'false')
  await tema.click()
  await expect(tema).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('html')).toHaveClass(/dark/)
})

for (const [tipo, nombre, destino] of [
  ['alta', 'Registrar mi predio', '/mis-predios?accion=alta'],
  ['cambio_propietario', 'Cambiar el propietario', '/mis-predios?accion=compra'],
  ['predial', 'Ir a Pagos del predial', '/recibos'],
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

const ciudadanoPortada = { rol: 'CIU', nombre: 'Ana', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
for (const caso of [
  { nombre: 'sin identidad confirmada', probada: false, predios: [], motivo: 'Primero confirma tu identidad en «Mi identidad».' },
  { nombre: 'sin predio vinculado', probada: true, predios: [], motivo: 'Primero vincula un predio a tu cuenta.' },
] as const) {
  test(`#1073 · ${caso.nombre}, el botón de iniciar se ve desactivado y dice por qué`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadanoPortada }))
    await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
      probada: caso.probada, tipo_persona: 'fisica', estado: caso.probada ? 'validada' : 'por_revisar', motivo: null, documentos: [], datos: datosCuenta,
    } }))
    await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: caso.predios }))
    await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.goto('/tramites')
    const ficha = page.getByRole('region', { name: 'Trámites en línea' }).getByRole('article').filter({ hasText: 'Subdivisión de predio' })
    const boton = ficha.getByRole('button', { name: 'Iniciar trámite de Subdivisión de predio' })
    await expect(boton).toBeDisabled()
    await expect(boton).toHaveAccessibleDescription(caso.motivo)
    // El alta no pide un predio vinculado.
    const alta = page.getByRole('region', { name: 'Trámites en línea' }).getByRole('article').filter({ hasText: 'Alta de predio' })
    if (caso.probada) await expect(alta.getByRole('link', { name: 'Iniciar trámite de Alta de predio' })).toBeVisible()
  })
}

test('#1145 · la portada pasa sus fotos, la primera son las escolleras y la aérea va después y se puede pausar o elegir', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.clock.install()
  await page.goto('/')
  const portada = page.getByRole('region', { name: 'El Catastro de Coatzacoalcos a tu alcance' })
  const visible = portada.locator('img.opacity-100')
  await expect(visible).toHaveAttribute('src', /portada-escolleras/)
  await expect(portada.locator('img')).toHaveCount(5)
  await page.screenshot({ path: 'test-results/portada-carrusel.png' })

  await page.clock.runFor(7500)
  await expect(visible).toHaveAttribute('src', /coatzacoalcos-aereo/)

  await portada.getByRole('button', { name: 'Pausar las fotos' }).click()
  await page.clock.runFor(20000)
  await expect(visible).toHaveAttribute('src', /coatzacoalcos-aereo/)
  await expect(portada.getByRole('button', { name: 'Pasar las fotos' })).toBeVisible()

  await portada.getByRole('button', { name: 'Coatzacoalcos y su río' }).click()
  await expect(visible).toHaveAttribute('src', /banner-verificar/)
  await expect(portada.getByRole('button', { name: 'Coatzacoalcos y su río' })).toHaveAttribute('aria-current', 'true')
})

test('#1145 · con «reducir movimiento» las fotos no pasan solas', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.clock.install()
  await page.goto('/')
  const portada = page.getByRole('region', { name: 'El Catastro de Coatzacoalcos a tu alcance' })
  await expect(portada.locator('img')).toHaveCount(5)
  await page.clock.runFor(20000)
  await expect(portada.locator('img.opacity-100')).toHaveAttribute('src', /portada-escolleras/)
  await expect(portada.getByRole('button', { name: 'Pasar las fotos' })).toBeVisible()
})
