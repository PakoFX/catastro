import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// #484: en teléfono el mapa se dibuja por software; con la máquina cargada, el recorrido de una prueba del editor pasa
// de los 30 s por defecto.
test.beforeEach(({ browserName: _ }, info) => {
  if (info.project.name === 'telefono') test.slow()
})

const anillo = [
  [-94.4587, 18.1451],
  [-94.4586, 18.1451],
  [-94.4586, 18.145],
  [-94.4587, 18.145],
]
const predio = (extra: object = {}) => ({
  uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d',
  rol: 'resultado',
  clave: null,
  estado: 'en_tramite',
  superficie_m2: '200.00',
  contorno: [],
  ...extra,
})
const orden = (estado: string, extra: object = {}) => ({
  id: 42,
  estado,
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
  predios: [predio()],
  lotes: [anillo],
  validacion: null,
  ...extra,
})
const lote = { valida: true, area_m2: '198.40', dentro_municipio: true, manzana: '001', traslape: null }
const valida = { ...lote, referencia_m2: '200.00', problema: null, dentro_origen: null, cuadra: null, lotes: [lote] }

const editor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:trazar:ot'] }
const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'movimiento:autorizar:todos'] }

async function simularApi(page: Page, sesion: object, detalle: object, validacion: Promise<void> = Promise.resolve()) {
  let actual = detalle
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', async (r) => {
    await validacion
    await r.fulfill({ json: valida })
  })
  await page.route('**/api/v1/ordenes-trabajo/42/autorizar', (r) => {
    actual = orden('cerrada', { validacion: valida, predios: [predio({ estado: 'activo', clave: '0104000010100100700001' })] })
    return r.fulfill({ json: actual })
  })
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  // Expediente del trámite (RF-EDI-01): el croquis se consulta sin salir del editor.
  await page.route(/\/api\/v1\/tramites\/[^/]+$/, (r) => r.fulfill({ json: tramite }))
  await page.route(/\/api\/v1\/tramites\/[^/]+\/documentos\/\d+\/archivo$/, (r) =>
    r.fulfill({ contentType: 'image/png', body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=', 'base64') }),
  )
}

const tramite = {
  folio: 'CAT-2026-000119',
  tipo: 'alta',
  estado: 'por_autorizar',
  titular: 'Ana Prueba',
  fecha_limite: '2026-12-31',
  fecha_solicitud: '2026-12-01T10:00:00-06:00',
  eventos: [],
  requisitos: [
    {
      clave: 'CROQUIS',
      nombre: 'Croquis de localización',
      obligatorio: true,
      documento: { id: 7, bytes: 70, estado: 'aprobado_manual', mime: 'image/png', subido_en: '2026-12-01T10:05:00-06:00' },
    },
    { clave: 'CARTA_PODER', nombre: 'Carta poder', obligatorio: false, documento: null },
  ],
}

test('#1123 · el editor regresa al trámite indicado por el folio', async ({ page }) => {
  const folio = 'CAT-2026-000123'
  await simularApi(page, director, orden('por_autorizar', { tramite_folio: folio }))
  await page.goto(`/personal/ordenes/42?folio=${folio}`)
  const regreso = page.getByRole('link', { name: 'Regresar al trámite' })
  await expect(regreso).toBeVisible()
  await expect(regreso).toHaveAttribute('href', `/personal/bandeja/${folio}`)
})

test('#1123 · con un folio inválido se conserva el regreso a órdenes', async ({ page }) => {
  await simularApi(page, editor, orden('abierta'))
  await page.goto('/personal/ordenes/42?folio=CAT-2026-123')
  await expect(page.getByRole('link', { name: 'Órdenes de trabajo' })).toHaveAttribute('href', '/personal/ordenes')
})

test('RF-MOV-01 · el Gestor ve el terreno declarado y la referencia en el mapa', async ({ page }) => {
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await simularApi(page, editor, orden('abierta', {
    lotes: [],
    terreno: 'casa_con_local',
    punto: [-94.4587, 18.1451],
    caja_colonia: [-94.4599, 18.1439, -94.4575, 18.1463],
    manzana_cercana: { id: 7, numero: '012', distancia_m: 8 },
  }))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByText('Manzana más cercana al punto: 012 (a 8 m)')).toBeVisible()
  const mapa = page.getByRole('region', { name: /Mapa del trazo/ })
  await expect(mapa.locator('[aria-label="Punto declarado por el ciudadano"]')).toBeInViewport()
  await expect(page.getByText('Domicilio declarado: Calle Prueba 12')).toBeVisible()
  await expect(page.getByText('Declaró: Casa con local')).toBeVisible()
  await expect(page.getByText('El ciudadano marcó su terreno en el mapa')).toBeVisible()
})

test('#506 · el Gestor ve la calle que eligió el ciudadano y si el trazo da a otra', async ({ page }) => {
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await simularApi(page, editor, orden('en_trazo', {
    calle_declarada: { calle: 'Miguel Hidalgo', entre_calles: ['Ignacio Zaragoza', 'Benito Juárez'], calle_del_trazo: 'Francisco I. Madero', coincide: false },
  }))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByText('Calle según el mapa: Miguel Hidalgo')).toBeVisible()
  await expect(page.getByText('Entre Ignacio Zaragoza y Benito Juárez')).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'El lote trazado da a Francisco I. Madero, no a Miguel Hidalgo.' })).toBeVisible()
})

test('RF-EDI-03 · la validación en vivo llega sin mover el panel', async ({ page }) => {
  let soltar = () => {}
  await simularApi(page, editor, orden('en_trazo'), new Promise<void>((r) => (soltar = r)))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByRole('heading', { name: 'OT-2026-0042' })).toBeVisible()
  await expect(page.getByLabel('Latitud del vértice 4')).toHaveValue('18.1450000')
  await expect(page.getByText('Sin manzana todavía')).toBeVisible()
  const enviar = page.getByRole('button', { name: 'Enviar a autorización' })
  await expect(enviar).toBeDisabled()
  await sinBrincos(
    page,
    {
      vertices: page.getByRole('heading', { name: 'Vértices (WGS84)' }),
      area: page.getByText('Área calculada (UTM 15N)'),
      municipio: page.getByText('Dentro del límite municipal'),
      aviso: page.getByRole('status').filter({ hasText: 'Director' }),
      enviar,
    },
    async () => {
      soltar()
      await expect(page.getByText('Dentro de la manzana 001')).toBeVisible()
      await expect(page.getByText('198.40 m²')).toBeVisible()
    },
  )
  await expect(enviar).toBeEnabled()
  await expect(page.getByText('0.8 %')).toBeVisible()
})

const regiones = [
  { id: 133, nombre: 'Región 02-28 · AGEB 182-2', distancia_m: 0, siguiente_numero: 19, ocupados: [1, 2, 18] },
  { id: 6, nombre: 'Región 01-06', distancia_m: 640, siguiente_numero: 4, ocupados: [1, 2, 3] },
  { id: 108, nombre: 'Región 02-58', distancia_m: 1250, siguiente_numero: 7, ocupados: [] },
]

test('#490 · el primer vértice va al punto que marcó el ciudadano', async ({ page }) => {
  await simularApi(page, editor, orden('abierta', { lotes: [], punto: [-94.5591382, 18.1551357] }))
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Agregar vértice' }).click()
  await expect(page.getByLabel(/Longitud del vértice 1/)).toHaveValue('-94.5591382')
  await expect(page.getByLabel(/Latitud del vértice 1/)).toHaveValue('18.1551357')
})

test('#524 · los vértices escritos en la tabla llevan el mapa a su trazo', async ({ page }) => {
  await simularApi(page, editor, orden('abierta', { lotes: [], punto: anillo[0], caja_colonia: [-94.4599, 18.1439, -94.4575, 18.1463] }))
  await page.goto('/personal/ordenes/42')
  const mapa = page.getByRole('region', { name: /Mapa del trazo/ })
  const marcador = page.getByLabel('Punto declarado por el ciudadano')
  // El marcador se pone cuando el mapa termina de cargar; en el CI eso pasa de los 5 s (#484).
  await expect(marcador).toBeVisible({ timeout: 15_000 })
  const dentro = async () => {
    const [m, c] = [await mapa.boundingBox(), await marcador.boundingBox()]
    return !!m && !!c && c.x >= m.x && c.x <= m.x + m.width && c.y >= m.y && c.y <= m.y + m.height
  }
  await expect.poll(dentro, { timeout: 15_000 }).toBe(true)

  // Otro terreno, a unos 5 km del punto del ciudadano.
  const lejos = [[-94.41, 18.1], [-94.4099, 18.1], [-94.4099, 18.0999]]
  for (let i = 0; i < lejos.length; i++) await page.getByRole('button', { name: 'Agregar vértice' }).click()
  for (const [i, [lon, lat]] of lejos.entries()) {
    await page.getByLabel(`Longitud del vértice ${i + 1}`).fill(String(lon))
    await page.getByLabel(`Longitud del vértice ${i + 1}`).press('Tab')
    await page.getByLabel(`Latitud del vértice ${i + 1}`).fill(String(lat))
    await page.getByLabel(`Latitud del vértice ${i + 1}`).press('Tab')
  }
  await expect.poll(dentro, { timeout: 15_000 }).toBe(false)
})

test('#652 · un vértice inválido vuelve al valor anterior y salir con cambios pide confirmación', async ({ page }) => {
  await simularApi(page, editor, orden('abierta', { lotes: [], punto: [-94.5591382, 18.1551357] }))
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Agregar vértice' }).click()
  const latitud = page.getByLabel(/Latitud del vértice 1/)
  await expect(latitud).toHaveValue('18.1551357')
  for (const basura of ['abc', 'NaN', '99999', '-1e400', '1e1', '45']) {
    await latitud.fill(basura)
    await latitud.press('Tab')
    await expect(latitud).toHaveValue('18.1551357')
    await expect(page.getByRole('status').filter({ hasText: 'La latitud del vértice 1 debe estar entre 17 y 19' })).toBeVisible()
  }

  // El trazo a medias no se ha guardado: salir pide confirmación y «Seguir editando» se queda.
  await page.getByRole('link', { name: 'Órdenes de trabajo' }).first().click()
  const dialogo = page.getByRole('dialog', { name: '¿Salir sin guardar el trazo?' })
  await expect(dialogo).toBeVisible()
  await dialogo.getByRole('button', { name: 'Seguir editando' }).click()
  await expect(dialogo).toBeHidden()
  await expect(page).toHaveURL(/\/personal\/ordenes\/42$/)
  await expect(latitud).toHaveValue('18.1551357')

  await page.getByRole('link', { name: 'Órdenes de trabajo' }).first().click()
  await dialogo.getByRole('button', { name: 'Salir sin guardar' }).click()
  await expect(page).toHaveURL(/\/personal\/ordenes$/)
})

test('RF-EDI-02 · en el mapa: Retroceso quita el último punto, Supr borra el polígono en la tabla y Ctrl+Z lo regresa', async ({ page }) => {
  await simularApi(page, editor, orden('abierta', { lotes: [], caja_colonia: [-94.4599, 18.1439, -94.4575, 18.1463] }))
  await page.goto('/personal/ordenes/42')
  const canvas = page.getByRole('region', { name: /Mapa del trazo/ }).locator('canvas')
  await expect(canvas).toBeVisible()
  const caja = (await canvas.boundingBox())!
  const cx = caja.width / 2
  const cy = caja.height / 2
  await page.getByRole('button', { name: 'Trazar polígono' }).click()
  // La ayuda del trazo va en el botón (title), no encima del mapa.
  await expect(page.getByRole('button', { name: 'Trazar polígono' })).toHaveAttribute('title', /Retroceso quita el último punto/)
  const esquinas = [[cx - 60, cy - 60], [cx + 60, cy - 60], [cx + 60, cy + 60], [cx - 60, cy + 60]] as const
  for (const [x, y] of esquinas) await canvas.click({ position: { x, y } })
  // Un clic de más, y Retroceso lo quita sin cancelar el trazo.
  await canvas.click({ position: { x: cx - 100, y: cy + 100 } })
  await page.keyboard.press('Backspace')
  await canvas.click({ position: { x: esquinas[0][0], y: esquinas[0][1] } })
  await expect(page.getByLabel('Latitud del vértice 4')).toBeVisible()
  await expect(page.getByLabel('Latitud del vértice 5')).toHaveCount(0)

  // Supr sobre el polígono elegido: el mapa, la tabla y el área quedan iguales (vacíos).
  await page.getByRole('button', { name: 'Seleccionar' }).click()
  await canvas.click({ position: { x: cx, y: cy } })
  await page.keyboard.press('Delete')
  await expect(page.getByLabel('Latitud del vértice 1')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Enviar a autorización' })).toBeDisabled()

  // Ctrl+Z lo regresa, y el botón «Deshacer» deshace lo anterior (el trazo entero).
  await page.keyboard.press('Control+z')
  await expect(page.getByLabel('Latitud del vértice 4')).toBeVisible()
  await page.getByRole('button', { name: 'Deshacer' }).click()
  await expect(page.getByLabel('Latitud del vértice 1')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Deshacer' })).toBeDisabled()
})

test('RF-EDI-04 · el contorno cruzado no marca en rojo el municipio ni la manzana, y lo que falta se avisa al abrir', async ({ page }) => {
  await simularApi(page, editor, orden('en_trazo', { falta_para_enviar: 'Falta la visita al predio: prográmala y registra su resultado antes de enviar el plano' }))
  const cruzado = { valida: false, area_m2: '0.00', dentro_municipio: false, manzana: null, traslape: null }
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) =>
    r.fulfill({ json: { ...cruzado, referencia_m2: '200.00', problema: 'El polígono se cruza consigo mismo', dentro_origen: null, cuadra: null, lotes: [cruzado] } }),
  )
  await page.goto('/personal/ordenes/42')
  await expect(page.getByRole('status').filter({ hasText: 'Antes de enviar: Falta la visita al predio' })).toBeVisible()
  await expect(page.getByText('El polígono se cruza consigo mismo')).toBeVisible()
  const fila = (texto: string) => page.getByRole('listitem').filter({ hasText: texto })
  await expect(fila('El contorno no se cruza consigo mismo')).toContainText('(no cumple)')
  await expect(fila('Dentro del límite municipal')).toContainText('(pendiente)')
  await expect(fila('Dentro de una manzana')).toContainText('(pendiente)')
})

test('Dos pestañas · si el trazo cambió en otra, guardar no lo pisa y ofrece recargar la orden', async ({ page }) => {
  await simularApi(page, editor, orden('en_trazo', { version_borrador: 'abc123' }))
  let version: unknown
  await page.route('**/api/v1/ordenes-trabajo/42/trazo', (r) => {
    version = r.request().postDataJSON().version
    return r.fulfill({
      status: 409,
      contentType: 'application/problem+json',
      json: { type: 'about:blank', title: 'Conflicto', status: 409, detail: 'El trazo de esta orden cambió en otra pestaña o por otra persona. Recarga la orden para ver el último antes de guardar' },
    })
  })
  await page.goto('/personal/ordenes/42')
  const enviar = page.getByRole('button', { name: 'Enviar a autorización' })
  await expect(enviar).toBeEnabled()
  await enviar.click()
  await expect(page.getByText(/cambió en otra pestaña/)).toBeVisible()
  expect(version).toBe('abc123')
  const detalle = page.waitForRequest((r) => r.url().endsWith('/api/v1/ordenes-trabajo/42') && r.method() === 'GET')
  await page.getByRole('button', { name: 'Recargar la orden' }).click()
  await detalle
})

test('#490 · sin punto del ciudadano, el primer vértice va al centro de lo que se ve', async ({ page }) => {
  await simularApi(page, editor, orden('abierta', { lotes: [], caja_colonia: [-94.4599, 18.1439, -94.4575, 18.1463] }))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByRole('region', { name: /Mapa del trazo/ })).toBeVisible()
  await page.getByRole('button', { name: 'Agregar vértice' }).click()
  const lon = Number(await page.getByLabel(/Longitud del vértice 1/).inputValue())
  const lat = Number(await page.getByLabel(/Latitud del vértice 1/).inputValue())
  expect(Math.abs(lon + 94.4587)).toBeLessThan(0.001)
  expect(Math.abs(lat - 18.1451)).toBeLessThan(0.001)
})

test('#490 · el rechazo del servidor se ve en el diálogo de la propuesta', async ({ page }) => {
  const gestor = { ...editor, permisos: [...editor.permisos, 'valor:proponer:todos'] }
  await simularApi(page, gestor, orden('abierta'))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) =>
    r.fulfill({ json: { ...valida, valida: false, manzana: null, problema: 'El trazo no cae dentro de una manzana', lotes: [{ ...lote, manzana: null }] } }))
  await page.route(/\/api\/v1\/ordenes-trabajo\/42\/regiones-manzana\?/, (r) => r.fulfill({ json: regiones }))
  await page.route('**/api/v1/ordenes-trabajo/42/propuestas-manzana', (r) =>
    r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { type: 'about:blank', title: 'Datos inválidos', status: 422, campos: { poligono: 'La manzana sale de su región' } },
    }))
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Proponer manzana nueva' }).click()
  await page.getByRole('button', { name: 'Enviar propuesta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Proponer manzana nueva' })
  await expect(dialogo.getByRole('radio', { name: '019 · siguiente libre' })).toBeChecked()
  await dialogo.getByLabel('Motivo').fill('Manzana indicada en el croquis')
  await dialogo.getByRole('button', { name: 'Enviar propuesta' }).click()
  await expect(dialogo.getByText('La manzana sale de su región')).toBeVisible()
  const axe = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(axe.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
})

test('PAK-19 · un alta sin manzana permite proponer su perímetro y retomar el lote', async ({ page }) => {
  // Recorre trazo, propuesta y retomar el lote: en CI rozaba los 30 s de escritorio.
  test.slow()
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const gestor = { ...editor, permisos: [...editor.permisos, 'valor:proponer:todos'] }
  const sinManzana = {
    ...valida,
    valida: false,
    manzana: null,
    problema: 'El trazo no cae dentro de una manzana',
    lotes: [{ ...lote, manzana: null }],
  }
  let aprobada = false
  let actual = orden('abierta')
  await simularApi(page, gestor, actual)
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({ json: aprobada ? valida : sinManzana }))
  await page.route(/\/api\/v1\/ordenes-trabajo\/42\/regiones-manzana\?/, (r) => r.fulfill({ json: regiones }))
  await page.route('**/api/v1/ordenes-trabajo/42/propuestas-manzana', (r) => {
    expect(r.request().postDataJSON()).toEqual({
      objetivo: 6,
      numero: 87,
      region: 'existente',
      motivo: 'Manzana indicada en el croquis',
      lote: anillo,
      poligono: [[-94.4588, 18.1451], ...anillo.slice(1)],
    })
    actual = orden('en_trazo', {
      validacion: sinManzana,
      propuesta_manzana: { id: 1, descripcion: 'Manzana 087 en Región 01-06 · orden 42', propuesta_en: '2026-12-10T12:00:00Z' },
    })
    return r.fulfill({ json: actual })
  })
  await page.goto('/personal/ordenes/42')
  const enviarLote = page.getByRole('button', { name: 'Enviar a autorización' })
  await expect(enviarLote).toBeDisabled()
  await page.getByRole('button', { name: 'Proponer manzana nueva' }).click()
  const longitud = page.getByLabel(/Longitud del vértice 1 \(Vértices de la manzana/)
  await longitud.fill('-94.4588')
  await longitud.press('Tab')
  await page.getByRole('button', { name: 'Enviar propuesta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Proponer manzana nueva' })
  // #490: llega elegida la región del lote y el siguiente número libre; «Otra…» abre la lista con buscador.
  await expect(dialogo.getByRole('radio', { name: 'Región 02-28 · AGEB 182-2 · aquí está el lote' })).toBeChecked()
  await expect(dialogo.getByRole('radio', { name: '019 · siguiente libre' })).toBeChecked()
  await expect(dialogo.getByRole('combobox')).toHaveCount(0)
  // #1052: sin error no queda hueco entre el subtítulo y «Región» (el aviso de error va junto a los botones).
  const subtitulo = (await dialogo.getByText('El lote quedará guardado en la orden mientras se revisa la propuesta.').boundingBox())!
  const region = (await dialogo.getByText('Región', { exact: true }).boundingBox())!
  expect(region.y - (subtitulo.y + subtitulo.height)).toBeLessThanOrEqual(24)
  await dialogo.getByRole('radio', { name: 'Otra región' }).check()
  await dialogo.getByRole('combobox').click()
  await page.getByRole('searchbox', { name: /Buscar región/ }).fill('01-06')
  await expect(page.getByRole('option')).toHaveCount(1)
  const axe = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(axe.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
  await page.getByRole('searchbox', { name: /Buscar región/ }).press('Enter')
  await expect(dialogo.getByRole('combobox')).toHaveText(/Región 01-06/)
  await expect(dialogo.getByRole('radio', { name: '004 · siguiente libre' })).toBeChecked()
  await dialogo.getByRole('radio', { name: 'Otra manzana' }).check()
  await dialogo.getByRole('combobox').nth(1).click()
  await page.getByRole('searchbox', { name: /Buscar número/ }).fill('87')
  await page.getByRole('option', { name: '087' }).click()
  await dialogo.getByLabel('Motivo').fill('Manzana indicada en el croquis')
  await dialogo.getByRole('button', { name: 'Enviar propuesta' }).click()
  // El toast dura unos segundos y en teléfono (WebGL por software) puede irse mientras el mapa redibuja: se comprueba
  // el aviso que se queda. #490: con la propuesta pendiente no se vuelve a proponer.
  await expect(page.getByText('Propuesta enviada: Manzana 087 en Región 01-06 · orden 42')).toBeVisible({ timeout: 15_000 })
  await expect(page.getByLabel(/Longitud del vértice 1 \(Vértices \(WGS84/)).toHaveValue('-94.4587000')
  await expect(enviarLote).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Proponer manzana nueva' })).toHaveCount(0)
  aprobada = true
  await page.getByRole('button', { name: 'Revalidar lote' }).click()
  await expect(enviarLote).toBeEnabled()
})

test('#490 · proponer manzana en una región nueva oculta el número y envía region nueva y tipo_zona urbana', async ({ page }) => {
  // Trazo, diálogo y envío: con varias pruebas a la vez rozaba los 30 s.
  test.slow()
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const gestor = { ...editor, permisos: [...editor.permisos, 'valor:proponer:todos'] }
  const sinManzana = {
    ...valida,
    valida: false,
    manzana: null,
    problema: 'El trazo no cae dentro de una manzana',
    lotes: [{ ...lote, manzana: null }],
  }
  let enviado: Record<string, unknown> | null = null
  let actual = orden('abierta')
  await simularApi(page, gestor, actual)
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({ json: sinManzana }))
  await page.route(/\/api\/v1\/ordenes-trabajo\/42\/regiones-manzana\?/, (r) => r.fulfill({ json: regiones }))
  await page.route('**/api/v1/ordenes-trabajo/42/propuestas-manzana', (r) => {
    enviado = r.request().postDataJSON()
    actual = orden('en_trazo', {
      validacion: sinManzana,
      propuesta_manzana: { id: 2, descripcion: 'Manzana 001 en región nueva · orden 42', propuesta_en: '2026-12-10T12:00:00Z' },
    })
    return r.fulfill({ json: actual })
  })
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Proponer manzana nueva' }).click()
  await page.getByRole('button', { name: 'Enviar propuesta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Proponer manzana nueva' })
  await dialogo.getByRole('radio', { name: 'Proponer una región nueva' }).check()
  await expect(dialogo.getByText('Zona de la región nueva: la de la región más cercana')).toBeVisible()
  await expect(dialogo.getByText('La manzana será la 001 de la región nueva')).toBeVisible()
  await expect(dialogo.getByText('Número de manzana')).toHaveCount(0)
  await dialogo.getByRole('radio', { name: 'Urbana', exact: true }).check()
  await dialogo.getByLabel('Motivo').fill('Zona de expansión fuera de regiones actuales')
  const axe = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(axe.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
  await dialogo.getByRole('button', { name: 'Enviar propuesta' }).click()
  await expect.poll(() => enviado, { timeout: 15_000 }).toMatchObject({
    objetivo: 133,
    region: 'nueva',
    tipo_zona: 'urbana',
    motivo: 'Zona de expansión fuera de regiones actuales',
  })
  expect(enviado).toMatchObject({ numero: 1 })
})

test('#490 · ampliar la región para cubrir la manzana envía region ampliar', async ({ page }) => {
  // Trazo, diálogo y envío: con varias pruebas a la vez rozaba los 30 s.
  test.slow()
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const gestor = { ...editor, permisos: [...editor.permisos, 'valor:proponer:todos'] }
  const sinManzana = {
    ...valida,
    valida: false,
    manzana: null,
    problema: 'El trazo no cae dentro de una manzana',
    lotes: [{ ...lote, manzana: null }],
  }
  let enviado: Record<string, unknown> | null = null
  let actual = orden('abierta')
  await simularApi(page, gestor, actual)
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({ json: sinManzana }))
  await page.route(/\/api\/v1\/ordenes-trabajo\/42\/regiones-manzana\?/, (r) => r.fulfill({ json: regiones }))
  await page.route('**/api/v1/ordenes-trabajo/42/propuestas-manzana', (r) => {
    enviado = r.request().postDataJSON()
    actual = orden('en_trazo', {
      validacion: sinManzana,
      propuesta_manzana: { id: 3, descripcion: 'Manzana 019 y ampliación de Región 02-28 · orden 42', propuesta_en: '2026-12-10T12:00:00Z' },
    })
    return r.fulfill({ json: actual })
  })
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Proponer manzana nueva' }).click()
  await page.getByRole('button', { name: 'Enviar propuesta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Proponer manzana nueva' })
  await dialogo.getByRole('radio', { name: 'Ampliar esta región para cubrir la manzana' }).check()
  await expect(dialogo.getByText('El límite de la región crece para incluir la manzana; el Director lo autoriza junto con la manzana.')).toBeVisible()
  await expect(dialogo.getByRole('radio', { name: '019 · siguiente libre' })).toBeChecked()
  await dialogo.getByLabel('Motivo').fill('La manzana rebasa el borde poniente de la región')
  await dialogo.getByRole('button', { name: 'Enviar propuesta' }).click()
  await expect.poll(() => enviado, { timeout: 15_000 }).toMatchObject({
    objetivo: 133,
    numero: 19,
    region: 'ampliar',
    motivo: 'La manzana rebasa el borde poniente de la región',
  })
})

test('PAK-19 · el sector rural previsto permite enviar el lote a autorización', async ({ page }) => {
  await simularApi(page, { ...editor, permisos: [...editor.permisos, 'valor:proponer:todos'] }, orden('abierta'))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({
    json: { ...valida, manzana: null, sector_rural: '900', lotes: [{ ...lote, manzana: null }] },
  }))
  // #746: en el CI (teléfono, WebGL por software) la validación nunca se pedía; si vuelve a pasar, falla aquí y lo dice.
  const validada = page.waitForResponse('**/api/v1/ordenes-trabajo/42/validar')
  await page.goto('/personal/ordenes/42')
  await validada
  await expect(page.getByText('Sector rural previsto 900')).toBeVisible({ timeout: 15_000 })
  await expect(page.getByRole('button', { name: 'Proponer manzana nueva' })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Enviar a autorización' })).toBeEnabled()
})

test('RF-EDI-04 · el Director autoriza el alta y aparece la clave', async ({ page }) => {
  await simularApi(page, autorizador, orden('por_autorizar', { validacion: valida }))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByRole('button', { name: 'Enviar a autorización' })).toHaveCount(0)
  await expect(page.getByLabel('Latitud del vértice 1')).toHaveCount(0)
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Clave 0104000010100100700001', { exact: true })).toBeVisible()
  await expect(page.getByText('Autorizada').first()).toBeVisible()
  // #524: ya autorizada, el panel dice qué quedó en el padrón, no las revisiones vacías.
  await expect(page.getByText('Superficie autorizada')).toBeVisible()
  await expect(page.getByText('200.00 m²')).toBeVisible()
  await expect(page.getByText(/El Director autorizó este trazo/)).toBeVisible()
  await expect(page.getByText('Área calculada (UTM 15N)')).toHaveCount(0)
})

test('RF-MOV-05 · la baja llega sin trazo y el Director la autoriza', async ({ page }) => {
  const madre = predio({ rol: 'origen', estado: 'activo', clave: '0104000010100100700001', superficie_m2: '120.00', contorno: [anillo] })
  const baja = (estado: string) => orden(estado, { tipo: 'baja', lotes: [], predios: [{ ...madre, estado: estado === 'cerrada' ? 'baja' : 'activo' }] })
  await simularApi(page, director, baja('por_autorizar'))
  let actual = baja('por_autorizar')
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/autorizar', (r) => r.fulfill({ json: (actual = baja('cerrada')) }))
  await page.goto('/personal/ordenes/42')
  // En el CI el mapa (WebGL por software) ocupa la página en «telefono» más de 15 s antes de pintar el panel.
  await expect(page.getByText('Predio a dar de baja')).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('button', { name: 'Regresar al editor' })).toHaveCount(0)
  await expect(page.getByLabel('Latitud del vértice 1')).toHaveCount(0)
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Baja autorizada')).toBeVisible()
  await expect(page.getByText('Predio dado de baja')).toBeVisible()
})

const autorizador = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'movimiento:autorizar:alta', 'movimiento:autorizar:todos'] }

test('Cambio de zona · el Director ve de qué zona a cuál y lo autoriza', async ({ page }) => {
  const madre = predio({ rol: 'origen', estado: 'activo', clave: '0104000010100100700001', contorno: [anillo] })
  const cambio = (estado: string) =>
    orden(estado, { tipo: 'cambio_zona', lotes: [], predios: [madre], zona: { actual: 'urbana', propuesta: 'suburbana', motivo: 'Dictamen 2026/114' } })
  await simularApi(page, director, cambio('por_autorizar'))
  let actual = cambio('por_autorizar')
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/autorizar', (r) => r.fulfill({ json: (actual = cambio('cerrada')) }))
  await page.goto('/personal/ordenes/42')
  await expect(page.getByText('Dictamen 2026/114')).toBeVisible()
  await expect(page.getByText('Suburbana', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Regresar al editor' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Cambio de zona autorizado')).toBeVisible()
})

test('RF-EDI-06 · al importar, «Usar este trazo» espera la revisión de traslapes del servidor', async ({ page }) => {
  let soltar = () => {}
  await simularApi(page, editor, orden('en_trazo'), new Promise<void>((r) => (soltar = r)))
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Importar archivo' }).click()
  const dialogo = page.getByRole('dialog')
  const csv = ['lon,lat', ...anillo.map(([lon, lat]) => `${lon},${lat}`)].join('\n')
  await dialogo.locator('input[type="file"]').setInputFiles({ name: 'lote.csv', mimeType: 'text/csv', buffer: Buffer.from(csv) })
  const usar = dialogo.getByRole('button', { name: 'Usar este trazo' })
  await expect(usar).toBeDisabled()
  soltar()
  await expect(usar).toBeEnabled()
})
test('KAT-13: el alta exenta permite llegar al final del dialogo en un telefono', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 640 })
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { ...director, nombre: 'Demo Director', permisos: ['movimiento:abrir:exento'] },
  }))
  await page.route('**/api/v1/ordenes-trabajo', (ruta) => ruta.fulfill({ json: [] }))
  await page.goto('/personal/ordenes')
  await page.getByRole('button', { name: /Bien municipal, ejido/ }).click()
  const dialogo = page.getByRole('dialog', { name: 'Alta sin cobro' })
  await expect(dialogo.getByLabel('Superficie en m²', { exact: true }).locator('..').getByText('m²', { exact: true })).toBeVisible()
  await expect(dialogo.getByRole('button', { name: 'Cerrar', exact: true })).toBeVisible()
  const confirmar = dialogo.getByRole('button', { name: 'Abrir alta' })
  await confirmar.scrollIntoViewIfNeeded()
  await expect(confirmar).toBeInViewport()
  expect((await dialogo.boundingBox())!.height).toBeLessThanOrEqual(576)
})

test('RF-EDI-01 · el croquis del expediente se ve sin salir del editor', async ({ page }) => {
  await simularApi(page, editor, orden('en_trazo'))
  await page.goto('/personal/ordenes/42')
  const expediente = page.getByRole('region', { name: 'Expediente del trámite' })
  const ver = expediente.getByRole('button', { name: 'Ver Croquis de localización' })
  await expect(ver).toBeVisible()
  await expect(expediente.getByText('Carta poder')).toHaveCount(0) // sin archivo no se lista
  await ver.click()
  await expect(page.getByRole('dialog').getByRole('img', { name: 'Croquis de localización' })).toBeVisible()
})

test('RF-EDI-06 · el cuadro de construcción se pega desde Excel', async ({ page }) => {
  await simularApi(page, editor, orden('en_trazo'))
  await page.goto('/personal/ordenes/42')
  await page.getByRole('button', { name: 'Importar archivo' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('O pega el cuadro de construcción').fill(['1\t340000\t2005000', '2\t340010\t2005000', '3\t340010\t2005012', '4\t340000\t2005012'].join('\n'))
  await expect(dialogo.getByText('Sin encabezado: se leyó como X, Y en UTM 15N')).toBeVisible()
  await expect(dialogo.getByRole('button', { name: 'Usar este trazo' })).toBeEnabled()
})

// #696: el Director rechaza una OT que sigue abierta; antes solo veía el aviso de revisar el área, sin botones.
test('#696 · el Director rechaza una OT abierta', async ({ page }) => {
  await simularApi(page, autorizador, orden('abierta', { lotes: [], validacion: null }))
  let rechazo: unknown = null
  await page.route('**/api/v1/ordenes-trabajo/42/rechazar', (r) => {
    rechazo = r.request().postDataJSON()
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/ordenes/42')
  await expect(page.getByRole('button', { name: 'Autorizar' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Rechazar en definitiva' })
  await dialogo.getByRole('textbox').fill('Se abrió por error: el predio ya existe')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect.poll(() => rechazo).toEqual({ motivo: 'Se abrió por error: el predio ya existe' })
})

test('#1054 · el alta sin visita procedente no se traza y lleva al trámite', async ({ page }) => {
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await simularApi(page, { ...editor, permisos: [...editor.permisos, 'tramite:ver:todos', 'documento:revisar:todos'] }, orden('abierta', { lotes: [], falta_para_trazar: 'Primero programa la visita al predio y registra su resultado; después podrás trazar' }))
  await page.goto('/personal/ordenes/42')
  const aviso = page.getByRole('status').filter({ hasText: 'Primero programa la visita al predio' })
  await expect(aviso).toBeVisible()
  await expect(page.getByRole('button', { name: 'Importar archivo' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Deshacer' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Enviar/ })).toHaveCount(0)
  // Los documentos se siguen consultando mientras tanto.
  await expect(page.getByRole('button', { name: 'Ver Croquis de localización' })).toBeVisible()
  expect((await new AxeBuilder({ page }).include('aside').analyze()).violations).toEqual([])
  await aviso.getByRole('link', { name: 'Ir al trámite' }).click()
  await expect(page).toHaveURL(/\/personal\/bandeja\/CAT-2026-000119$/)
})

test('Fusión · muestra el aviso, el chip de unión, la leyenda, la tabla plegada y el botón de confirmación', async ({ page }) => {
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const anilloVecino = [
    [-94.4586, 18.1451],
    [-94.4585, 18.1451],
    [-94.4585, 18.145],
    [-94.4586, 18.145],
  ]
  const fusion = orden('en_trazo', {
    tipo: 'fusion',
    predios: [
      predio({ uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d', rol: 'resultado', estado: 'activo', clave: '0104000010100104900001', superficie_m2: '100.00', contorno: [anillo] }),
      predio({ uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070e', rol: 'origen', estado: 'activo', clave: '0104000010100105000001', superficie_m2: '100.00', contorno: [anilloVecino] }),
    ],
    lotes: [anillo],
  })
  await simularApi(page, editor, fusion)
  await page.goto('/personal/ordenes/42')
  await expect(
    page.getByRole('status').filter({
      hasText: 'La unión ya viene trazada con el contorno de los 2 predios, con los huecos entre ellos ya cerrados. Revisa que coincida con el croquis y confírmala. Si no coincide, devuelve o rechaza el trámite.',
    }),
  ).toBeVisible()
  await expect(page.getByText('Revisando la unión de 2 predios')).toBeVisible()
  await expect(page.getByText(/Trazando en la manzana/)).toHaveCount(0)
  const simbologia = page.getByRole('list', { name: 'Simbología del mapa' })
  await expect(simbologia.getByText('Predios que se unen')).toBeVisible()
  await expect(simbologia.getByText('Referencia', { exact: true })).toHaveCount(0)
  // La unión no se dibuja: ni vértices que mover, ni importar, deshacer o descartar.
  await expect(page.getByLabel(/Latitud del vértice 1/)).toHaveCount(0)
  for (const nombre of ['Deshacer', 'Importar archivo', 'Descartar']) await expect(page.getByRole('button', { name: nombre })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Confirmar unión y enviar al Director' })).toBeEnabled()
  await expect(page.getByRole('button', { name: 'Enviar a autorización' })).toHaveCount(0)
  const axe = await new AxeBuilder({ page }).include('aside').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(axe.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`)).toEqual([])
})

test('Subdivisión · muestra el aviso de corte sin plegar la tabla de vértices', async ({ page }) => {
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const subdivision = orden('en_trazo', {
    tipo: 'subdivision',
    predios: [predio({ rol: 'origen', estado: 'activo', clave: '0104000010100104900001', contorno: [anillo] })],
    lotes: [anillo],
  })
  await simularApi(page, editor, subdivision)
  await page.goto('/personal/ordenes/42')
  await expect(
    page.getByRole('status').filter({
      hasText: 'Corta el predio en los lotes que marca el plano. Los lotes tienen que cubrir todo el predio original, sin huecos ni encimarse.',
    }),
  ).toBeVisible()
  await expect(page.getByLabel(/Latitud del vértice 1/)).toBeVisible()
  await expect(page.getByText('Ajustar vértices')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Enviar a autorización' })).toBeEnabled()
})
