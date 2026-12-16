import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'
import { datosCuenta } from './datos-cuenta'

// Mis predios con el mapa a pantalla completa: el mapa llena todo bajo el encabezado y el panel (lista, ficha y
// acciones) flota encima; a la izquierda en escritorio, abajo en el teléfono. API simulada (page.route).

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const mio = (uuid: string, clave: string, calle: string) => ({
  uuid,
  clave,
  colonia: 'Centro',
  calle_frente: calle,
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
})
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const B = '01a1d405-582f-7a5c-aa4b-0cc1dec0070b'
const ficha = (uuid: string, calle: string) => ({
  ...mio(uuid, '0104000010100100700001', calle),
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '0.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
})

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [mio(A, '0104000010100100700001', 'Hidalgo'), mio(B, '0104000010100100700002', 'Juárez')] }),
  )
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/vinculaciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha(A, 'Hidalgo') }))
  await page.route(`**/api/v1/predios/${B}`, (r) => r.fulfill({ json: ficha(B, 'Juárez') }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

const mapa = (page: Page) => page.getByRole('region', { name: /Mapa de tus predios/ })
const panel = (page: Page) => page.getByRole('region', { name: 'Mis predios' })

test('Una cuenta sin predios puede identificar cómo agregar uno', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [] }))
  await page.goto('/mis-predios')
  await expect(page.getByRole('link', { name: 'Pagos del predial', exact: true })).toHaveAttribute('href', '/recibos')
  await expect(panel(page).getByText(/Abre «Agregar predios» sobre el mapa/)).toBeVisible()
  await page.getByText('Agregar predios', { exact: true }).click()
  await expect(page.getByText(/Si ya está a tu nombre en el padrón/)).toBeVisible()
  await expect(page.getByText(/Si aún no está en el padrón/)).toBeVisible()
  await expect(page.getByText(/Si está registrado a nombre de otra persona/)).toBeVisible()
  await page.getByRole('link', { name: 'Vincular predio', exact: true }).click()
  await expect(page.getByText('Agrega a tu cuenta un predio a tu nombre con el folio de su último recibo predial.')).toBeVisible()
})

test('RF-MAP-04 · el mapa llena la pantalla bajo el encabezado, sin pie de página, y el panel flota encima', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })

  const ventana = page.viewportSize()!
  const m = (await mapa(page).boundingBox())!
  expect(m.x).toBe(0)
  expect(Math.round(m.width)).toBe(ventana.width)
  const leyenda = page.getByRole('list', { name: 'Simbología del mapa' })
  await expect(leyenda).toBeInViewport({ ratio: 1 })
  for (const texto of ['Colonia', 'Región', 'Manzana', 'Selección', 'Casa', 'Predio propio']) {
    await expect(leyenda.getByText(texto, { exact: true })).toBeVisible()
  }
  const caja = (await leyenda.boundingBox())!
  expect(caja.y).toBeCloseTo(m.y + m.height, 0)
  expect(caja.y + caja.height).toBeCloseTo(ventana.height, 0)
  await expect(page.getByRole('contentinfo')).toHaveCount(0)
  const ayuda = page.getByRole('button', { name: '¿Te ayudo?' })
  const acceso = page.getByRole('button', { name: 'Accesibilidad', exact: true })
  const cajaAcceso = (await acceso.boundingBox())!
  expect(cajaAcceso.y + cajaAcceso.height).toBeLessThanOrEqual((await ayuda.boundingBox())!.y)
  await acceso.click({ trial: true })
  await ayuda.click({ trial: true })
  await page.getByRole('button', { name: 'Plano', exact: true }).click({ trial: true })

  // El panel queda dentro del mapa (encima), no a un lado.
  const p = (await panel(page).boundingBox())!
  expect(p.y).toBeGreaterThanOrEqual(m.y)
  expect(p.y + p.height).toBeLessThanOrEqual(m.y + m.height + 0.5)
  await page.getByRole('button', { name: 'Ocultar panel de Mis predios' }).click()
  await expect(page.getByRole('combobox', { name: 'Predio', exact: true })).toBeHidden()
  await expect(mapa(page)).toBeVisible()
  await page.getByRole('button', { name: 'Mostrar panel de Mis predios' }).click()
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Vincular predio' })).toBeHidden()
  await page.getByText('Agregar predios', { exact: true }).click()
  await expect(page.getByRole('link', { name: 'Vincular predio' })).toBeVisible()
})

test('RF-MAP-04 · elegir otro predio cambia la ficha sin mover el mapa ni el panel', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })

  await sinBrincos(page, { mapa: mapa(page), panel: panel(page) }, async () => {
    const selector = page.getByRole('combobox', { name: 'Predio', exact: true })
    await selector.click()
    await page.getByRole('option', { name: /Juárez 12/ }).click()
    await expect(page.getByRole('heading', { name: 'Juárez 12', level: 2 })).toBeVisible()
  })
})

test('EVE-14 · la ficha muestra la superficie del plano y, si difiere, también la de la escritura', async ({ page }) => {
  await simularApi(page)
  await page.route(`**/api/v1/predios/${B}`, (r) =>
    r.fulfill({ json: { ...ficha(B, 'Juárez'), superficie_m2: '123.00', superficie_calc_m2: '91.00' } }),
  )
  await page.goto('/mis-predios')
  const ficha1 = page.getByRole('region', { name: 'Hidalgo 12' })
  await expect(ficha1.getByText('Superficie', { exact: true })).toBeVisible({ timeout: 15_000 })
  await expect(ficha1.getByText('100.00 m²', { exact: true })).toBeVisible()
  await expect(ficha1.getByText(/Escritura/)).toHaveCount(0)

  await page.getByRole('combobox', { name: 'Predio', exact: true }).click()
  await page.getByRole('option', { name: /Juárez 12/ }).click()
  const ficha2 = page.getByRole('region', { name: 'Juárez 12' })
  await expect(ficha2.getByText('Superficie del plano')).toBeVisible()
  await expect(ficha2.getByRole('definition').filter({ hasText: /^91\.00 m²/ })).toBeVisible()
  await expect(ficha2.getByText('Escritura 123.00 m² · diferencia −32.00 m²')).toBeVisible()
})

test('RF-MOV-01 · el alta envía la colonia, el punto, la calle del mapa y la declaración del terreno', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/colonias', (r) => r.fulfill({
    json: [
      { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] },
      { id: 34, nombre: 'María de la Piedad', codigo_postal: '96410', bbox: [-94.49, 18.13, -94.47, 18.15] },
    ],
  }))
  const tramite = {
    folio: 'CAT-2026-000315', tipo: 'alta', estado: 'recibido', titular: 'DEMO CIU',
    fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-10T10:00:00-06:00', eventos: [], requisitos: [],
  }
  await page.route('**/api/v1/tramites/alta', (r) => r.fulfill({ status: 201, json: tramite }))
  await page.route(`**/api/v1/tramites/${tramite.folio}`, (r) => r.fulfill({ json: tramite }))
  await page.route('**/api/v1/calles/cercanas?**', (r) => r.fulfill({
    json: [
      { id: 7, nombre: 'Miguel Hidalgo', tipo_vialidad: 'Calle', distancia_m: 8 },
      { id: 9, nombre: 'Ignacio Zaragoza', tipo_vialidad: 'Calle', distancia_m: 45 },
      { id: 11, nombre: 'Benito Juárez', tipo_vialidad: 'Avenida', distancia_m: 60 },
      // Otro tramo de la misma calle: no se repite en la lista.
      { id: 13, nombre: 'Miguel Hidalgo', tipo_vialidad: 'Calle', distancia_m: 90 },
    ],
  }))
  await page.route('**/api/v1/colonias/en-punto?**', (r) => r.fulfill({ json: { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] } }))

  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Alta de predio', exact: true }).click()
  const dialogo = page.getByRole('region', { name: 'Dar de alta un predio' })
  const superficie = dialogo.getByLabel('Superficie según la escritura (m²) (opcional)', { exact: true })
  await expect(superficie.locator('..').getByText('m²', { exact: true })).toBeVisible()
  await superficie.fill('120')
  const colonia = dialogo.getByRole('textbox', { name: 'Colonia' })
  const selector = dialogo.getByRole('region', { name: 'Mapa para marcar tu terreno' })
  await colonia.fill('MARIA')
  await expect(dialogo.getByRole('button', { name: 'Centro', exact: true })).toHaveCount(0)
  const resultado = dialogo.getByRole('button', { name: 'María de la Piedad' })
  await resultado.scrollIntoViewIfNeeded()
  await sinBrincos(page, { colonia, selector }, async () => {
    await resultado.click()
    await expect(colonia).toHaveValue('María de la Piedad')
  })
  await dialogo.getByRole('button', { name: 'Cambiar colonia' }).click()
  await dialogo.getByRole('button', { name: 'Centro', exact: true }).click()
  await expect(colonia).toHaveValue('Centro')

  const canvas = selector.locator('canvas')
  const marcador = selector.locator('[aria-label="Punto de tu terreno"]')
  await canvas.click({ position: { x: 100, y: 100 } })
  await expect(marcador).toHaveCount(1)
  await dialogo.getByRole('button', { name: 'Quitar punto' }).click()
  await expect(marcador).toHaveCount(0)
  await canvas.click({ position: { x: 130, y: 110 } })
  await expect(marcador).toHaveCount(1)
  // La colonia sale del punto.
  await expect(dialogo.getByText('Según el mapa, tu terreno está en Centro.')).toBeVisible()
  // #506: con el punto, la calle sale del catálogo del mapa (o se escribe) y se eligen las «entre calles».
  const calle = dialogo.getByRole('combobox', { name: 'Tu calle' })
  // #987: se eligen solas la más cercana y las dos siguientes, sin repetir la calle de otro tramo.
  await expect(calle).toHaveText('Miguel Hidalgo')
  await expect(dialogo.getByRole('combobox', { name: 'Entre la calle (opcional)' })).toHaveText('Ignacio Zaragoza')
  await expect(dialogo.getByRole('combobox', { name: 'Y la calle (opcional)' })).toHaveText('Avenida Benito Juárez')
  await expect(dialogo.getByText('Pusimos las calles más cercanas al punto que marcaste. Puedes cambiarlas.')).toBeVisible()
  await calle.click()
  await page.getByRole('option', { name: 'No aparece: la escribo' }).click()
  await expect(dialogo.getByLabel('Nombre de tu calle')).toBeVisible()
  await calle.click()
  await page.getByRole('option', { name: 'Miguel Hidalgo · a 8 m' }).click()
  // Elegida del mapa, ya no se escribe: solo el número.
  await expect(dialogo.getByLabel('Nombre de tu calle')).toHaveCount(0)
  const exterior = dialogo.getByLabel('Número exterior', { exact: true })
  const interior = dialogo.getByLabel('Interior o depto. (opcional)', { exact: true })
  await expect(exterior.locator('..').getByText('#', { exact: true })).toBeVisible()
  await expect(interior.locator('..').getByText('#', { exact: true })).toBeVisible()
  await exterior.fill('12')
  await interior.fill('B')
  // Las «entre calles» no ofrecen la calle del predio ni la que ya se eligió en la otra.
  const entre1 = dialogo.getByRole('combobox', { name: 'Entre la calle (opcional)' })
  const entre2 = dialogo.getByRole('combobox', { name: 'Y la calle (opcional)' })
  await entre1.click()
  await expect(page.getByRole('option', { name: /Miguel Hidalgo/ })).toHaveCount(0)
  await page.getByRole('option', { name: 'Ignacio Zaragoza · a 45 m' }).click()
  await entre2.click()
  await expect(page.getByRole('option', { name: /Miguel Hidalgo|Ignacio Zaragoza/ })).toHaveCount(0)
  await page.getByRole('option', { name: 'Avenida Benito Juárez · a 60 m' }).click()
  // Si la calle del predio pasa a ser una de las «entre calles», esa se quita y vuelve a «Sin especificar».
  await calle.click()
  await page.getByRole('option', { name: 'Avenida Benito Juárez · a 60 m' }).click()
  await expect(entre2).toHaveText('Sin especificar')
  await expect(entre1).toHaveText('Ignacio Zaragoza')
  await calle.click()
  await page.getByRole('option', { name: 'Miguel Hidalgo · a 8 m' }).click()
  await entre2.click()
  await page.getByRole('option', { name: 'Avenida Benito Juárez · a 60 m' }).click()
  await expect(dialogo.getByText('Elige calles distintas')).toHaveCount(0)
  // #306: tarjetas con radio; «Por determinar» va elegida mientras no se diga otra cosa.
  const terreno = dialogo.getByRole('group', { name: '¿Qué hay en el terreno? (opcional)' })
  await expect(terreno.getByRole('radio', { name: /^Por determinar/ })).toBeChecked()
  await terreno.getByRole('radio', { name: /^Casa de 2 pisos/ }).check()
  await expect(terreno.getByRole('radio', { name: /^Casa de 2 pisos/ })).toBeChecked()

  // #595: la solicitud ya es válida, pero Enter en un campo no dispara el envío.
  const formulario = dialogo.locator('form')
  await formulario.evaluate((elemento) => elemento.addEventListener('submit', () => elemento.setAttribute('data-envio', 'si')))
  await exterior.press('Enter')
  await expect(formulario).not.toHaveAttribute('data-envio', 'si')
  await expect(dialogo).toBeVisible()

  const solicitud = page.waitForRequest((r) => r.url().endsWith('/api/v1/tramites/alta') && r.method() === 'POST')
  await dialogo.getByRole('button', { name: 'Solicitar alta' }).press('Enter')
  const cuerpo = (await solicitud).postDataJSON()
  expect(cuerpo).toMatchObject({ colonia_id: 12, domicilio: 'Miguel Hidalgo 12 int. B', numero_exterior: '12', superficie_m2: '120', terreno: 'casa_2', calle_id: 7, entre_calles: [9, 11], punto: [expect.any(Number), expect.any(Number)] })
  expect(cuerpo).not.toHaveProperty('entre_1')
  expect(cuerpo.punto[0]).toBeCloseTo(-94.46, 1)
  expect(cuerpo.punto[1]).toBeCloseTo(18.14, 1)
  await expect(page).toHaveURL(/mis-tramites\/CAT-2026-000315$/)
})

test('el alta llena sola la manzana del punto y respeta la que la persona escribe', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/colonias', (r) => r.fulfill({ json: [{ id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] }] }))
  await page.route('**/api/v1/colonias/en-punto?**', (r) => r.fulfill({ json: { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] } }))
  await page.route('**/api/v1/calles/cercanas?**', (r) => r.fulfill({ json: [
    { id: 7, nombre: 'Miguel Hidalgo', tipo_vialidad: 'Calle', distancia_m: 8 },
    // Un nombre largo no se sale de su columna.
    { id: 9, nombre: 'Francisco Florentino Domínguez Ramírez', tipo_vialidad: 'Calle', distancia_m: 40 },
    { id: 11, nombre: 'Privada Framboyanes', tipo_vialidad: 'Privada', distancia_m: 55 },
  ] }))
  // Cada punto cae en otra manzana; el tercero, en ninguna.
  let llamada = 0
  await page.route('**/api/v1/manzanas/en-punto?**', (r) => {
    llamada++
    return llamada === 1 ? r.fulfill({ json: { numero: '025' } })
      : llamada === 2 ? r.fulfill({ json: { numero: '028' } })
      : r.fulfill({ status: 404, contentType: 'application/problem+json', json: { type: 'about:blank', title: 'No encontrado', status: 404 } })
  })

  await page.goto('/mis-predios/alta')
  const alta = page.getByRole('region', { name: 'Dar de alta un predio' })
  const canvas = alta.getByRole('region', { name: 'Mapa para marcar tu terreno' }).locator('canvas')
  const manzana = alta.getByLabel('Manzana (opcional)')
  await canvas.click({ position: { x: 100, y: 100 } })
  await expect(manzana).toHaveValue('025')
  await expect(alta.getByText('Tomada del mapa; cámbiala si no es.')).toBeVisible()
  const entre1 = alta.getByRole('combobox', { name: 'Entre la calle (opcional)' })
  await expect(entre1).toHaveText(/Francisco Florentino/)
  const columna = (await entre1.locator('xpath=..').boundingBox())!
  const caja = (await entre1.boundingBox())!
  expect(caja.x + caja.width).toBeLessThanOrEqual(columna.x + columna.width + 1)

  // El fondo satelital se elige sin marcar otro punto.
  const satelital = alta.getByRole('group', { name: 'Fondo del mapa' }).getByRole('button', { name: 'Satelital' })
  await satelital.click()
  await expect(satelital).toHaveAttribute('aria-pressed', 'true')
  expect(llamada).toBe(1)
  await expect(manzana).toHaveValue('025')

  // Otro punto: cambia con él.
  await canvas.click({ position: { x: 140, y: 120 } })
  await expect(manzana).toHaveValue('028')
  // Escrita a mano, ya no se toca aunque se mueva el punto.
  await manzana.fill('7')
  await canvas.click({ position: { x: 180, y: 140 } })
  await expect.poll(() => llamada).toBe(3)
  await expect(manzana).toHaveValue('7')
})

test('#987 · al mover el punto se respeta la calle elegida a mano y se avisa si ya no está cerca', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/colonias', (r) => r.fulfill({ json: [{ id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] }] }))
  await page.route('**/api/v1/colonias/en-punto?**', (r) => r.fulfill({ json: { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] } }))
  // Cada punto trae sus calles: el segundo ya no tiene la Avenida Juárez.
  let llamada = 0
  await page.route('**/api/v1/calles/cercanas?**', (r) => {
    llamada++
    const juarez = { id: 11, nombre: 'Benito Juárez', tipo_vialidad: 'Avenida', distancia_m: 60 }
    return r.fulfill({ json: llamada === 1
      ? [{ id: 7, nombre: 'Miguel Hidalgo', tipo_vialidad: 'Calle', distancia_m: 8 }, { id: 9, nombre: 'Ignacio Zaragoza', tipo_vialidad: 'Calle', distancia_m: 45 }, juarez]
      : llamada === 2
        ? [{ id: 9, nombre: 'Ignacio Zaragoza', tipo_vialidad: 'Calle', distancia_m: 5 }, { id: 7, nombre: 'Miguel Hidalgo', tipo_vialidad: 'Calle', distancia_m: 30 }, { ...juarez, distancia_m: 70 }]
        : [{ id: 9, nombre: 'Ignacio Zaragoza', tipo_vialidad: 'Calle', distancia_m: 6 }, { id: 15, nombre: 'Morelos', tipo_vialidad: 'Calle', distancia_m: 20 }] })
  })

  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Alta de predio', exact: true }).click()
  const dialogo = page.getByRole('region', { name: 'Dar de alta un predio' })
  const canvas = dialogo.getByRole('region', { name: 'Mapa para marcar tu terreno' }).locator('canvas')
  const calle = dialogo.getByRole('combobox', { name: 'Tu calle' })
  const entre1 = dialogo.getByRole('combobox', { name: 'Entre la calle (opcional)' })
  const entre2 = dialogo.getByRole('combobox', { name: 'Y la calle (opcional)' })
  await canvas.click({ position: { x: 100, y: 100 } })
  await expect(calle).toHaveText('Miguel Hidalgo')
  // Elige a mano la Avenida Juárez como su calle.
  await calle.click()
  await page.getByRole('option', { name: 'Avenida Benito Juárez · a 60 m' }).click()

  // Otro punto donde la Juárez sigue cerca: se queda, y las demás se eligen otra vez.
  await canvas.click({ position: { x: 140, y: 120 } })
  await expect(calle).toHaveText('Avenida Benito Juárez')
  await expect(entre1).toHaveText('Ignacio Zaragoza')
  await expect(entre2).toHaveText('Miguel Hidalgo')
  await expect(dialogo.getByText('Pusimos las calles más cercanas al punto que marcaste. Puedes cambiarlas.')).toBeVisible()

  // Otro punto donde ya no está: se pone la más cercana y se avisa.
  await canvas.click({ position: { x: 180, y: 140 } })
  await expect(calle).toHaveText('Ignacio Zaragoza')
  await expect(entre1).toHaveText('Morelos')
  await expect(entre2).toHaveText('Sin especificar')
  await expect(dialogo.getByText('Moviste el punto y una calle que elegiste ya no queda cerca: la cambiamos. Revísala.')).toBeVisible()

  // «La escribo» también es una elección: otro punto no la cambia ni esconde lo escrito.
  await calle.click()
  await page.getByRole('option', { name: 'No aparece: la escribo' }).click()
  await dialogo.getByLabel('Nombre de tu calle').fill('Callejón Sin Nombre')
  await canvas.click({ position: { x: 120, y: 160 } })
  await expect(entre1).toHaveText('Ignacio Zaragoza')
  await expect(calle).toHaveText('No aparece: la escribo')
  await expect(dialogo.getByLabel('Nombre de tu calle')).toHaveValue('Callejón Sin Nombre')

  // Sin punto, ninguna calle del mapa se queda escondida.
  await dialogo.getByLabel('No puedo marcarlo en el mapa').check()
  await expect(calle).toHaveCount(0)
  // Al volver al mapa, las calles se eligen de nuevo desde cero.
  await dialogo.getByLabel('No puedo marcarlo en el mapa').uncheck()
  await expect(calle).toHaveText('Ignacio Zaragoza')
  await expect(entre1).toHaveText('Morelos')
})

test('RF-MOV-01 · el alta pide el número con reglas claras y avisa si el punto cae en otra colonia', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/colonias', (r) => r.fulfill({
    json: [
      { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] },
      { id: 34, nombre: 'María de la Piedad', codigo_postal: '96410', bbox: [-94.49, 18.13, -94.47, 18.15] },
    ],
  }))
  let conColonia = true
  await page.route('**/api/v1/colonias/en-punto?**', (r) => conColonia
    ? r.fulfill({ json: { id: 34, nombre: 'María de la Piedad', codigo_postal: '96410', bbox: [-94.49, 18.13, -94.47, 18.15] } })
    : r.fulfill({ status: 404, contentType: 'application/problem+json', json: { type: 'about:blank', title: 'No encontrado', status: 404 } }))
  await page.route('**/api/v1/calles/cercanas?**', (r) => r.fulfill({ json: [] }))
  const tramite = {
    folio: 'CAT-2026-000316', tipo: 'alta', estado: 'recibido', titular: 'DEMO CIU',
    fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-10T10:00:00-06:00', eventos: [], requisitos: [],
  }
  await page.route('**/api/v1/tramites/alta', (r) => r.fulfill({ status: 201, json: tramite }))
  await page.route(`**/api/v1/tramites/${tramite.folio}`, (r) => r.fulfill({ json: tramite }))

  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Alta de predio', exact: true }).click()
  const dialogo = page.getByRole('region', { name: 'Dar de alta un predio' })
  // La coma decimal se acepta y viaja con punto.
  await dialogo.getByLabel(/Superficie según la escritura/).fill('120,5')

  // Sin punto, el envío pide marcarlo (o decir que no se puede).
  await dialogo.getByRole('button', { name: 'Solicitar alta' }).click()
  await expect(dialogo.getByText(/Toca el mapa donde está tu terreno/)).toBeVisible()

  // Eligió Centro, pero el punto cae en María de la Piedad: se corrige sola y se le dice.
  await dialogo.getByRole('textbox', { name: 'Colonia' }).fill('centro')
  await dialogo.getByRole('button', { name: 'Centro', exact: true }).click()
  const canvas = dialogo.getByRole('region', { name: 'Mapa para marcar tu terreno' }).locator('canvas')
  await canvas.click({ position: { x: 100, y: 100 } })
  await expect(dialogo.getByText('Cambiamos la colonia a María de la Piedad: ahí cae el punto que marcaste.')).toBeVisible()
  await expect(dialogo.getByRole('textbox', { name: 'Colonia' })).toHaveValue('María de la Piedad')
  // Sin calles cerca, se escribe.
  await expect(dialogo.getByText('No encontramos calles del mapa cerca de ese punto; escribe la tuya.')).toBeVisible()
  await dialogo.getByLabel('Calle', { exact: true }).fill('Prolongación Hidalgo')

  // El número lleva al menos un dígito; «Sin número» lo reemplaza.
  const numero = dialogo.getByLabel('Número exterior')
  await numero.fill('abc')
  await numero.blur()
  await expect(dialogo.getByText(/Escribe el número, p\. ej\. 12, 12-A o Mz 3 Lt 5/)).toBeVisible()
  await numero.fill('12-A')
  await numero.blur()
  await expect(dialogo.getByText(/Escribe el número, p\. ej\./)).toHaveCount(0)
  // #1041: la casilla no queda pegada al campo de abajo (Manzana en escritorio, Interior en teléfono).
  const casilla = (await dialogo.getByText('Sin número', { exact: true }).boundingBox())!
  const abajo = await Promise.all(['Manzana (opcional)', 'Interior o depto. (opcional)'].map(async (t) => (await dialogo.getByText(t, { exact: true }).boundingBox())!.y))
  expect(Math.min(...abajo.filter((y) => y > casilla.y)) - (casilla.y + casilla.height)).toBeGreaterThanOrEqual(16)
  await dialogo.getByLabel('Sin número').check()
  await expect(dialogo.getByLabel('Número exterior')).toHaveCount(0)
  await dialogo.getByLabel(/Interior o depto/).fill('B')
  // #984: manzana, lote y edificio son opcionales y van dentro del domicilio.
  await dialogo.getByLabel('Manzana (opcional)').fill('3')
  await dialogo.getByLabel('Lote (opcional)').fill('5')
  await dialogo.getByLabel('Edificio o torre (opcional)').fill('Torre B')

  const solicitud = page.waitForRequest((r) => r.url().endsWith('/api/v1/tramites/alta') && r.method() === 'POST')
  await dialogo.getByRole('button', { name: 'Solicitar alta' }).click()
  const cuerpo = (await solicitud).postDataJSON()
  expect(cuerpo).toMatchObject({ colonia_id: 34, superficie_m2: '120.5', domicilio: 'Prolongación Hidalgo S/N Mz 3 Lt 5 edif. Torre B int. B', calle_id: null })
  expect(cuerpo).not.toHaveProperty('numero_exterior') // #1173: «Sin número»
  await expect(page).toHaveURL(/mis-tramites\/CAT-2026-000316$/)

  // Un punto fuera de toda colonia lo dice y deja seguir (#1139).
  conColonia = false
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Alta de predio', exact: true }).click()
  await page.getByRole('region', { name: 'Dar de alta un predio' }).getByRole('region', { name: 'Mapa para marcar tu terreno' }).locator('canvas').click({ position: { x: 100, y: 100 } })
  await expect(page.getByText(/no cae en ninguna colonia del mapa\. Puedes continuar/)).toBeVisible()
})

test('#1139 · el alta no sigue con un punto fuera del municipio; sin colonia ni superficie sí', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/calles/cercanas?**', (r) => r.fulfill({ json: [] }))
  const respuestas = {
    centro: { json: { id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] } },
    fuera: { status: 422, contentType: 'application/problem+json', json: { type: 'validacion-fallida', title: 'Hay datos por corregir', status: 422, campos: { lng: 'Fuera' } } },
    sinColonia: { status: 404, contentType: 'application/problem+json', json: { type: 'no-encontrado', title: 'No encontrado', status: 404 } },
  }
  let caso: keyof typeof respuestas = 'centro'
  await page.route('**/api/v1/colonias', (r) => r.fulfill({ json: [respuestas.centro.json] }))
  await page.route('**/api/v1/colonias/en-punto?**', (r) => r.fulfill(respuestas[caso]))
  const envios: Record<string, unknown>[] = []
  const tramite = {
    folio: 'CAT-2026-000317', tipo: 'alta', estado: 'recibido', titular: 'DEMO CIU',
    fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-10T10:00:00-06:00', eventos: [], requisitos: [],
  }
  await page.route('**/api/v1/tramites/alta', (r) => {
    envios.push(r.request().postDataJSON())
    return r.fulfill({ status: 201, json: tramite })
  })
  await page.route(`**/api/v1/tramites/${tramite.folio}`, (r) => r.fulfill({ json: tramite }))

  await page.goto('/mis-predios/alta')
  const alta = page.getByRole('region', { name: 'Dar de alta un predio' })
  const canvas = alta.getByRole('region', { name: 'Mapa para marcar tu terreno' }).locator('canvas')
  const colonia = alta.getByRole('textbox', { name: 'Colonia' })
  await expect(alta.getByText('Si no la sabes, se mide en la visita.')).toBeVisible()
  await canvas.click({ position: { x: 100, y: 100 } })
  await expect(colonia).toHaveValue('Centro')
  await alta.getByLabel('Calle', { exact: true }).fill('Camino vecinal')
  await alta.getByLabel('Sin número').check()

  // Fuera del municipio: se explica, se quita la colonia del punto anterior y no se envía.
  caso = 'fuera'
  await canvas.click({ position: { x: 140, y: 100 } })
  await expect(alta.getByText(/Ese punto está fuera del municipio de Coatzacoalcos/)).toBeVisible()
  await expect(colonia).toHaveValue('')
  await alta.getByRole('button', { name: 'Solicitar alta' }).click()
  await expect(alta.getByText(/Ese punto está fuera del municipio de Coatzacoalcos/)).toBeVisible()
  expect(envios).toEqual([])

  // Dentro, pero sin colonia en el mapa: avisa y deja seguir, también sin la superficie.
  caso = 'sinColonia'
  await canvas.click({ position: { x: 180, y: 100 } })
  await expect(alta.getByText(/Puedes continuar: la colonia queda por definir/)).toBeVisible()
  await expect(alta.getByText(/fuera del municipio/)).toHaveCount(0)
  await alta.getByRole('button', { name: 'Solicitar alta' }).click()
  await expect(page).toHaveURL(/mis-tramites\/CAT-2026-000317$/)
  expect(envios).toHaveLength(1)
  expect(envios[0]).toMatchObject({ colonia_id: null, domicilio: 'Camino vecinal S/N' })
  expect(envios[0]).not.toHaveProperty('superficie_m2')
  expect(envios[0]).not.toHaveProperty('ubicacion')
})

test('#523 · el mapa del alta abre con los créditos plegados y se ven con la «i»', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Alta de predio', exact: true }).click()
  const selector = page.getByRole('region', { name: 'Dar de alta un predio' }).getByRole('region', { name: 'Mapa para marcar tu terreno' })
  const creditos = selector.locator('.maplibregl-ctrl-attrib')
  await expect(creditos).toHaveClass(/maplibregl-compact/)
  await expect(creditos).not.toHaveClass(/maplibregl-compact-show/)
  await expect(creditos.getByText(/INEGI/)).toBeHidden()
  await creditos.locator('summary').click()
  await expect(creditos.getByText(/INEGI/)).toBeVisible()
})

for (const ancho of [360, 768, 1280, 1920]) {
  test(`#990 · los trámites abren en una página completa a ${ancho} px`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simularApi(page)
    await page.goto('/mis-predios')
    await page.getByRole('combobox', { name: 'Predio', exact: true }).click()
    await page.getByRole('option', { name: /Juárez 12/ }).click()
    // El enlace cambia de predio al terminar de elegirlo: con varias pruebas a la vez, el clic llegaba antes.
    const tramites = page.getByRole('link', { name: 'Trámites del predio' })
    await expect(tramites).toHaveAttribute('href', new RegExp(`predio=${B}`))
    await tramites.click()

    await expect(page).toHaveURL((url) => url.pathname === '/mis-predios/tramites' && url.searchParams.get('predio') === B)
    await expect(page.getByRole('heading', { name: 'Trámites del predio', level: 1 })).toBeVisible()
    await expect(mapa(page)).toHaveCount(0)
    // Desde Mis predios, el menú sigue marcando Mis predios.
    await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Mis predios' })).toHaveAttribute('aria-current', 'page')
    const resumen = page.getByRole('region', { name: 'Predio seleccionado', exact: true })
    await expect(resumen.getByRole('combobox')).toContainText('Juárez 12')
    const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
    for (const titulo of ['Documentos catastrales', 'Impuesto predial', 'Movimientos del predio']) {
      await expect(acciones.getByRole('heading', { name: titulo })).toBeVisible()
    }
    const cajaResumen = (await resumen.boundingBox())!
    const cajaAcciones = (await acciones.boundingBox())!
    expect(cajaAcciones.width).toBeGreaterThanOrEqual(ancho * 0.88)
    expect(cajaAcciones.x).toBeCloseTo(cajaResumen.x)
    expect(cajaAcciones.y).toBeGreaterThanOrEqual(cajaResumen.y + cajaResumen.height + 16)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(ancho)
    for (const boton of await acciones.getByRole('button').all()) {
      await boton.evaluate((elemento) => elemento.scrollIntoView({ block: 'center' }))
      await boton.click({ trial: true })
      await expect(boton).toBeInViewport({ ratio: 1 })
    }
    if (ancho === 360) {
      const { violations } = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
      expect(violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
    }
    await page.getByRole('link', { name: 'Volver a Mis predios' }).click()
    await expect(page).toHaveURL((url) => url.pathname === '/mis-predios' && url.searchParams.get('predio') === B)
    await expect(page.getByRole('heading', { name: 'Juárez 12', level: 2 })).toBeVisible()
  })
}

test('#990 · un predio que no aparece en la cuenta no muestra acciones', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios/tramites?predio=01a1d405-582f-7a5c-aa4b-0cc1dec0070c')
  await expect(page.getByText('No encontramos ese predio en tu cuenta.')).toBeVisible()
  await expect(page.getByRole('region', { name: 'Acciones del predio seleccionado' })).toHaveCount(0)
  await page.getByRole('combobox', { name: 'Predio', exact: true }).click()
  await page.getByRole('option', { name: /Hidalgo 12/ }).click()
  await expect(page.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeEnabled()
})

test('#990 · el asistente conserva el predio elegido y la solicitud abre su expediente', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }))
  const t = {
    folio: 'CAT-2026-000391', tipo: 'cedula', estado: 'recibido', titular: 'DEMO CIU',
    fecha_limite: '2026-12-31', fecha_solicitud: '2026-12-10T10:00:00-06:00', eventos: [], requisitos: [],
  }
  await page.route('**/api/v1/tramites', (r) => r.fulfill({ status: 201, json: t }))
  await page.route(`**/api/v1/tramites/${t.folio}`, (r) => r.fulfill({ json: t }))
  await page.goto(`/mis-predios?predio=${B}`)
  await page.getByRole('button', { name: '¿Te ayudo?' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Orientación de Catastro' })
  await dialogo.getByRole('button', { name: 'Necesito un documento de mi predio' }).click()
  await dialogo.getByRole('button', { name: 'Los datos de mi predio' }).click()
  await dialogo.getByRole('link', { name: 'Pedir cédula catastral' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-predios/tramites'
    && url.searchParams.get('predio') === B && url.searchParams.get('tipo') === 'cedula')

  const solicitud = page.waitForRequest((r) => r.url().endsWith('/api/v1/tramites') && r.method() === 'POST')
  await page.getByRole('button', { name: 'Solicitar cédula catastral' }).click()
  expect((await solicitud).postDataJSON()).toEqual({ tipo: 'cedula', predio: B })
  await expect(page).toHaveURL(`/mis-tramites/${t.folio}`)
})

test('RF-TRA · la página muestra el trámite elegido y lo conserva al cambiar de predio', async ({ page }) => {
  await simularApi(page)
  const cedula = page.getByRole('button', { name: 'Solicitar cédula catastral' })
  const constancia = page.getByRole('button', { name: 'Constancia de no adeudo' })

  // Sin tipo: la cédula es la principal y no hay aviso.
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText(/Servicio elegido/)).toHaveCount(0)
  await expect(cedula).toBeHidden()
  await page.getByRole('link', { name: 'Trámites del predio' }).click()
  await expect(cedula).toHaveAttribute('data-variant', 'default')
  await expect(constancia).toHaveAttribute('data-variant', 'outline')

  // Desde la ficha de constancia, solo se puede continuar con esa solicitud.
  await page.goto('/mis-predios?tipo=no_adeudo')
  await expect(page).toHaveURL(/\/mis-predios\/tramites\?tipo=no_adeudo$/)
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible()
  await expect(constancia).toBeHidden()
  const selector = page.getByRole('combobox', { name: 'Predio', exact: true })
  await selector.click()
  await page.getByRole('option', { name: /Hidalgo 12/ }).click()
  await expect(page.getByRole('tab', { name: 'Trámites' })).toHaveCount(0)
  await expect(constancia).toHaveAttribute('data-variant', 'default')
  await expect(cedula).toHaveCount(0)
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('button')).toHaveCount(1)
  await expect(acciones.getByRole('link', { name: 'Ver requisitos de Constancia de no adeudo' })).toHaveAttribute('href', '/servicios/no_adeudo')

  // Elegir otro predio conserva el trámite elegido.
  await selector.click()
  await page.getByRole('option', { name: /Juárez 12/ }).click()
  await expect(selector).toContainText('Juárez 12')
  await expect(page).toHaveURL(/tipo=no_adeudo/)
  await expect(constancia).toHaveAttribute('data-variant', 'default')

  // Un tipo que no existe se ignora.
  await page.goto('/mis-predios?tipo=otro')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText(/Servicio elegido/)).toHaveCount(0)
})

test('EVE-8 · RF-VIN-05 · el diálogo sugiere los predios a la CURP de la cuenta sin mover el formulario', async ({ page }) => {
  await simularApi(page)
  let responder: () => void = () => {}
  const listo = new Promise<void>((r) => (responder = r))
  await page.route('**/api/v1/predios/vincular/sugerencias', async (r) => {
    await listo
    await r.fulfill({
      json: {
        identificador: 'LOOA531113HTCPBN07',
        predios: [
          { colonia: 'Centro', tipo_predio: 'urbano', termina_en: '0008' },
          { colonia: null, tipo_predio: 'rural', termina_en: null },
        ],
      },
    })
  })
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Vincular predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  const identificador = dialogo.getByRole('textbox', { name: 'Tu CURP o RFC' })
  const folio = dialogo.getByRole('textbox', { name: 'Folio del último recibo predial' })
  const vincular = dialogo.getByRole('button', { name: 'Vincular', exact: true })

  await sinBrincos(page, { identificador, folio, vincular }, async () => {
    responder()
    await expect(dialogo.getByText('clave que termina en 0008')).toBeVisible()
  })
  await expect(dialogo.getByText('clave que termina en 0008')).toBeVisible()
  await expect(dialogo.getByText('Colonia sin registrar')).toBeVisible()
  await expect(dialogo.getByText('aún sin clave')).toBeVisible()

  await dialogo.getByRole('button', { name: /Centro/ }).click()
  await expect(identificador).toHaveValue('LOOA531113HTCPBN07')
  await expect(folio).toBeFocused()
})

test('EVE-8 · sin sugerencias el diálogo lo dice en el mismo espacio', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Vincular predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  await expect(dialogo.getByRole('textbox', { name: 'Tu CURP o RFC' })).toBeVisible()
  await expect(dialogo.getByText('Aún no encontramos predios con tu CURP o RFC', { exact: false })).toBeVisible()
  await expect(dialogo.getByRole('button', { name: /clave que termina/ })).toHaveCount(0)
})

const porNombre = (extra: object = {}) => ({
  id: 3,
  estado: 'pendiente',
  colonia: 'Centro',
  tipo_predio: 'urbano',
  termina_en: '0008',
  creada_en: '2026-12-10T10:00:00-06:00',
  motivo: null,
  predio: null,
  clave: null,
  cuenta_nombre: null,
  cuenta_curp: null,
  cuenta_correo: null,
  dueno_nombre: null,
  dueno_curp: null,
  ...extra,
})

test('EVE-8 · si solo coincide el nombre, se pide revisión al Gestor con el mismo folio, sin mover el diálogo', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
  const enviados: unknown[] = []
  await page.route('**/api/v1/predios/vinculaciones', (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: enviados.length ? [porNombre()] : [] })
    const cuerpo = r.request().postDataJSON() as { folio_recibo: string }
    enviados.push(cuerpo)
    if (cuerpo.folio_recibo !== 'TES-2026-0001234')
      return r.fulfill({
        status: 422,
        contentType: 'application/problem+json',
        json: { type: 'about:blank', title: 'Datos inválidos', status: 422, campos: { folio_recibo: 'No encontramos un predio con ese folio a tu nombre' } },
      })
    return r.fulfill({ status: 201, json: porNombre() })
  })
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Vincular predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  const folio = dialogo.getByRole('textbox', { name: 'Folio del último recibo predial' })
  const casilla = dialogo.getByRole('checkbox', { name: 'El predio está a mi nombre, pero con otra CURP o RFC' })
  const vincular = dialogo.getByRole('button', { name: 'Vincular', exact: true })
  const pedir = dialogo.getByRole('button', { name: 'Pedir revisión al Gestor' })
  const sugeridos = dialogo.getByRole('region', { name: 'Predios a tu nombre' })
  // #1134: se ve y se anuncia de solo lectura: candado, sin anillo de foco y con un borde neutro.
  const identificador = dialogo.getByRole('textbox', { name: 'Tu CURP o RFC' })
  await expect(identificador).toHaveValue(datosCuenta.curp)
  await expect(identificador).not.toBeEditable()
  await expect(identificador).toHaveAttribute('aria-readonly', 'true')
  await expect(identificador).toHaveAccessibleDescription('Es la de tu cuenta y no se puede cambiar aquí.')
  await expect(identificador.locator('..').locator('svg')).toBeVisible()
  const estilo = () => identificador.evaluate((e) => ({ borde: getComputedStyle(e).borderTopColor, sombra: getComputedStyle(e).boxShadow }))
  const enReposo = await estilo()
  await identificador.click()
  await expect(identificador).toBeFocused()
  await expect.poll(async () => (await estilo()).borde).not.toBe(enReposo.borde)
  await folio.focus()
  const anillo = await folio.evaluate((e) => getComputedStyle(e).getPropertyValue('--tw-ring-shadow'))
  await identificador.focus()
  expect(await identificador.evaluate((e) => getComputedStyle(e).getPropertyValue('--tw-ring-shadow'))).not.toBe(anillo)
  // #1066: un solo botón principal, y desactivado dice qué falta. La casilla lo cambia sin mover nada.
  await expect(vincular).toBeDisabled()
  await expect(vincular).toHaveAccessibleDescription('Escribe el folio.')
  await expect(pedir).toHaveCount(0)
  await expect(sugeridos).toContainText('Aún no encontramos predios')
  const antes = await vincular.boundingBox()
  await casilla.check()
  await expect(vincular).toHaveCount(0)
  await expect(pedir).toBeDisabled() // sin folio no se puede pedir
  await expect(pedir).toHaveAccessibleDescription('Escribe el folio.')
  expect(await pedir.boundingBox()).toEqual(antes)
  await expect(dialogo.getByText('Un Gestor lo revisa con el folio que escribiste', { exact: false })).toBeVisible()

  await folio.fill('tes-2026-0009999')
  await sinBrincos(page, { folio, pedir, sugeridos }, async () => {
    await pedir.click()
    await expect(dialogo.getByRole('alert').filter({ hasText: 'No encontramos un predio con ese folio a tu nombre' })).toBeVisible()
  })
  await folio.fill('TES-2026-0001234')
  await sinBrincos(page, { folio, pedir, sugeridos }, async () => {
    await pedir.click()
    await expect(dialogo.getByRole('status').filter({ hasText: 'Un Gestor está revisando el predio que termina en 0008.' })).toBeVisible()
  })
  expect(enviados).toEqual([{ folio_recibo: 'TES-2026-0009999' }, { folio_recibo: 'TES-2026-0001234' }])
})

test('EVE-8 · el diálogo recuerda la última solicitud por nombre y su motivo de rechazo', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
  await page.route('**/api/v1/predios/vinculaciones', (r) =>
    r.fulfill({ json: [porNombre({ estado: 'rechazada', motivo: 'La INE no corresponde al dueño' })] }),
  )
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Vincular predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  await expect(dialogo.getByText('El Gestor rechazó el predio que termina en 0008: La INE no corresponde al dueño')).toBeVisible()
})

test('RF-CTA-16 · con la identidad en revisión, «Mis predios» no ofrece vincular: pide validarla primero', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { estado: 'por_revisar', probada: false, tipo_persona: 'fisica', motivo: null, documentos: [], datos: datosCuenta } }),
  )
  await page.goto('/mis-predios')
  await expect(page.getByRole('heading', { name: 'Antes valida tu identidad' })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText('Agregar predios', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Mis predios', level: 1 })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Ir a Mi identidad' })).toHaveAttribute('href', '/identidad')
})

test('#638 · RF-VIN-01 · la persona moral, con los datos de otra persona, espera a que el dueño acepte', async ({ page }) => {
  await simularApi(page)
  // #959: solo la persona moral vincula predios de otra persona.
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...ciudadano, rol: 'MOR' } }))
  await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
  await page.route('**/api/v1/predios/vincular', (r) => r.fulfill({ status: 202 }))
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click({ timeout: 15_000 })
  await page.getByRole('link', { name: 'Vincular predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  await dialogo.getByRole('textbox', { name: 'CURP o RFC del propietario' }).fill('LOOA531113HTCPBN07')
  await dialogo.getByRole('textbox', { name: 'Folio del último recibo predial' }).fill('TES-2026-0001234')
  await dialogo.getByRole('button', { name: 'Vincular', exact: true }).click()
  await expect(page.getByText('Verás el predio cuando el dueño acepte', { exact: false })).toBeVisible()
  await expect(dialogo).toHaveCount(0)
  await expect(page.getByText('Predio vinculado')).toHaveCount(0)
})

test('#855 · #959 · con la identidad validada, el ciudadano solo vincula predios a su nombre', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await expect(page.getByText(/Si falta uno a tu nombre, vincúlalo/)).toBeVisible()
  await expect(page.getByText(/otra persona: le pediremos/)).toHaveCount(0)
  await page.getByRole('link', { name: 'Vincular predio', exact: true }).click()
  const dialogo = page.getByRole('region', { name: 'Vincular un predio' })
  await expect(dialogo.getByRole('textbox', { name: 'Tu CURP o RFC' })).toHaveValue(datosCuenta.curp)
  // #1066: sale de la cuenta y no se edita; el encabezado dice lo mismo que el formulario.
  await expect(dialogo.getByRole('textbox', { name: 'Tu CURP o RFC' })).not.toBeEditable()
  await expect(page.getByText('Agrega a tu cuenta un predio a tu nombre con el folio de su último recibo predial.')).toBeVisible()
  expect((await new AxeBuilder({ page }).include('main').analyze()).violations).toEqual([])
  await expect(dialogo.getByText(/Para el predio de otra persona/)).toHaveCount(0)
  await expect(dialogo.getByRole('link', { name: 'Mi identidad' })).toHaveCount(0)
})

test('RF-MAP-01 · #912 al alejar hasta el tope, la ciudad sigue llenando el mapa', async ({ page }) => {
  await simularApi(page)
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [] }))
  await page.goto('/mis-predios')
  // Abre en z14. Con el tope viejo (z11) hacían falta tres clics; ahora el mínimo es el zoom con el que la mancha
  // urbana cubre el mapa (~12 en escritorio y en el teléfono), así que al segundo clic ya no se aleja más.
  const alejar = page.getByRole('button', { name: 'Zoom out' })
  await expect(alejar).toBeEnabled({ timeout: 15_000 })
  await alejar.click()
  await expect(alejar).toBeEnabled()
  await alejar.click()
  await expect(alejar).toBeDisabled()
})

// #955: el asistente y los enlaces guardados llegan con la acción elegida; cada una tiene su propia pantalla.
const pantallas = { vincular: 'vincular', alta: 'alta', compra: 'cambio-propietario' } as const
for (const [accion, titulo] of [['vincular', 'Vincular un predio'], ['alta', 'Dar de alta un predio'], ['compra', 'Cambio de propietario']] as const) {
  test(`#955 · ?accion=${accion} lleva a la pantalla «${titulo}»`, async ({ page }) => {
    await simularApi(page)
    await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
    await page.goto(`/mis-predios?accion=${accion}`)
    await expect(page.getByRole('heading', { name: titulo, level: 1 })).toBeVisible({ timeout: 15_000 })
    await expect(page).toHaveURL(new RegExp(`/mis-predios/${pantallas[accion]}$`))
    await page.getByRole('link', { name: 'Volver a Mis predios' }).click()
    await expect(page.getByRole('heading', { name: 'Mis predios', level: 1 })).toBeVisible({ timeout: 15_000 })
  })
}

const caminoAsistente = {
  vincular: ['Mi predio no aparece', 'Sí, quiero vincularlo', 'Vincular mi predio', 'Vincular un predio'],
  alta: ['Mi predio no aparece', 'No, quiero registrarlo', 'Registrar mi predio', 'Dar de alta un predio'],
  compra: [null, 'Vendí o compré un predio', 'Cambiar el propietario', 'Cambio de propietario'],
} as const
for (const [accion, [grupo, opcion, boton, titulo]] of Object.entries(caminoAsistente)) {
  test(`#955 · desde «Mis predios», «¿Te ayudo?» lleva a «${titulo}» (${accion}) cada vez`, async ({ page }) => {
    await simularApi(page)
    await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
      probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [], datos: datosCuenta,
    } }))
    await page.route('**/api/v1/predios/vincular/sugerencias', (r) => r.fulfill({ json: { identificador: null, predios: [] } }))
    await page.goto('/mis-predios')
    await expect(page.getByRole('heading', { name: 'Mis predios', level: 1 })).toBeVisible({ timeout: 15_000 })
    for (let vez = 0; vez < 2; vez++) {
      await page.getByRole('button', { name: '¿Te ayudo?' }).click()
      const ayuda = page.getByRole('dialog', { name: 'Orientación de Catastro' })
      if (grupo) await ayuda.getByRole('button', { name: grupo }).click()
      await ayuda.getByRole('button', { name: opcion, exact: true }).click()
      await ayuda.getByRole('link', { name: boton }).click()
      await expect(page.getByRole('heading', { name: titulo, level: 1 })).toBeVisible()
      await expect(page).not.toHaveURL(/accion=/)
      // Regresa con el historial; si no sabe de qué página se llegó, dice «Regresar» (#1046).
      await page.getByRole('link', { name: /^(Volver a Mis predios|Regresar)$/ }).click()
      await expect(page.getByRole('heading', { name: 'Mis predios', level: 1 })).toBeVisible()
    }
  })
}
