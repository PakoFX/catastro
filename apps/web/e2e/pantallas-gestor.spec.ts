import { expect, test, type Locator, type Page } from '@playwright/test'

// #685 · RF-47, RF-CAS-01: pantallas del Gestor más ordenadas. API simulada (page.route), sin base.

const FOLIO = 'CAT-2026-000685'
const gestor = {
  rol: 'GES',
  nombre: 'Ana Gestora Demo',
  elevada: true,
  segundo_factor: true,
  tiene_efirma: false,
  permisos: ['tramite:ver:todos', 'documento:revisar:todos', 'cedula:editar:todos', 'identidad:validar:todos'],
}
const renglon = (n: number, dias: number, asignado: string | null) => ({
  folio: `CAT-2026-00068${n}`,
  tipo: 'cedula',
  estado: 'en_revision',
  fecha_solicitud: '2026-12-01T09:00:00Z',
  fecha_limite: '2026-12-22',
  titular: 'Constructora del Golfo de Coatzacoalcos, S.A. de C.V.',
  clave: '0104000010100100200006',
  direccion: 'Avenida Ignacio Zaragoza 404, Colonia Centro',
  asignado,
  dias_habiles: dias,
  devolucion: null,
  orden: null,
  mio: asignado === gestor.nombre,
})
const detalle = (requisitos: object[]) => ({
  folio: FOLIO,
  tipo: 'cedula',
  estado: 'en_revision',
  fecha_solicitud: '2026-12-01T09:00:00Z',
  fecha_limite: '2026-12-22',
  dias_habiles: 2,
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  gestor: gestor.nombre,
  director: null,
  eventos: [
    { de: null, a: 'recibido', creado_en: '2026-12-01T09:00:00Z', motivo: null, quien: 'Solicitante' },
    { de: 'recibido', a: 'en_revision', creado_en: '2026-12-01T10:00:00Z', motivo: null, quien: 'Solicitante' },
  ],
  requisitos,
})
const requisito = (clave: string, nombre: string, estado: string) => ({
  clave,
  nombre,
  obligatorio: true,
  condicion: null,
  documento: { id: clave.length, estado, mime: 'application/pdf', bytes: 1024, subido_en: '2026-12-01T09:30:00Z', motivo_rechazo: null },
})
const caso = {
  asignado: gestor.nombre,
  mio: true,
  motivo_cambio: null,
  porcentaje: null,
  transmite: null,
  clave_solicitada: null,
  causa_baja: null,
  falta_aceptar: false,
  visitas: [],
  tipos_documento: [{ clave: 'INE', nombre: 'Identificación oficial (INE)' }],
  devolucion: null,
  movimientos: [{ tipo: 'tomar', por: gestor.nombre, de: null, a: gestor.nombre, motivo: null, creado_en: '2026-12-01T11:00:00Z' }],
}

async function simular(page: Page, requisitos: object[] = [requisito('ESCRITURA', 'Escritura o título de propiedad', 'en_revision_manual')]) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/tramites?**', (r) => {
    const libres = new URL(r.request().url()).searchParams.get('caso') === 'libres'
    const elementos = libres ? [renglon(1, 1, null)] : [renglon(1, 1, null), renglon(2, 9, gestor.nombre), renglon(3, -2, gestor.nombre)]
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle(requisitos) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/identidades**', (r) => r.fulfill({
    json: [{ usuario_id: 7, nombre: 'DEMO CIU', identificador: 'XAXX010101HNEXXXA4', tipo_persona: 'fisica', correo: 'ciu@demo.catastro.example', estado: 'por_revisar', enviada_en: '2026-12-09T10:00:00Z' }],
  }))
}

async function sinScrollDeLado(tabla: Locator) {
  const contenedor = tabla.locator('xpath=ancestor::*[@data-slot="table-container"][1]')
  expect(await contenedor.evaluate((n) => n.scrollWidth - n.clientWidth)).toBeLessThanOrEqual(1)
}

for (const ancho of [390, 1280]) {
  test(`#685 · a ${ancho} px la bandeja muestra el plazo, el estado y quién lo lleva sin desplazar`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simular(page)
    await page.goto('/personal/bandeja')
    const tabla = page.getByRole('table', { name: 'Bandeja de trámites' })
    const fila = tabla.getByRole('row').filter({ hasText: 'CAT-2026-000681' })
    await expect(fila).toContainText('Queda 1 día hábil')
    await expect(fila).toContainText('Sin asignar')
    await sinScrollDeLado(tabla)
    // Las cuatro columnas (plazo, folio, estado y quién lo lleva) caben en la ventana.
    for (const celda of await fila.getByRole('cell').all()) {
      const caja = (await celda.boundingBox())!
      expect(caja.x + caja.width).toBeLessThanOrEqual(ancho)
    }
  })
}

test('#685 · las pestañas de la bandeja cambian de quién son los casos', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/bandeja')
  const pestanas = page.getByRole('navigation', { name: 'Casos' })
  await expect(pestanas.getByRole('link', { name: 'Todos' })).toHaveAttribute('aria-current', 'page')
  await pestanas.getByRole('link', { name: 'Míos' }).click()
  await expect(page).toHaveURL(/caso=mios/)
  await expect(pestanas.getByRole('link', { name: 'Míos' })).toHaveAttribute('aria-current', 'page')
  await pestanas.getByRole('link', { name: 'Libres' }).click()
  await expect(page).toHaveURL(/caso=libres/)
})

test('#685 · en el detalle, las acciones del caso van arriba y hay un solo historial', async ({ page }) => {
  await simular(page)
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const barra = page.locator('section', { has: page.getByRole('heading', { name: 'Caso', exact: true }) })
  await expect(barra.getByRole('button', { name: 'Pedir soltar el caso' })).toBeVisible()
  await expect(barra).toContainText('Quedan 2 días hábiles')
  // Antes, en el teléfono, las acciones quedaban a unos 2,500 px, debajo del historial y los datos; ahora, justo
  // debajo del estado del trámite.
  const pedir = (await barra.getByRole('button', { name: 'Pedir documento' }).boundingBox())!
  console.log(`Pedir documento en y=${Math.round(pedir.y)}`)
  expect(pedir.y).toBeLessThan(1100)
  const historial = page.getByRole('heading', { name: 'Historial', exact: true })
  expect((await barra.boundingBox())!.y).toBeLessThan((await historial.boundingBox())!.y)
  await expect(page.getByRole('heading', { name: 'Historial del caso' })).toHaveCount(0)
  await expect(page.getByText(`${gestor.nombre} tomó el caso.`)).toBeVisible()
  // El Gestor no se repite en los datos de la solicitud.
  await expect(page.locator('dl > div').filter({ has: page.locator('dt', { hasText: /^Gestor$/ }) })).toHaveCount(0)
  // La barra ya no se queda fija al bajar (flotaba encima del expediente y del historial): sube con la página.
  const antes = (await barra.boundingBox())!.y
  await page.mouse.wheel(0, 2000)
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
  const bajado = await page.evaluate(() => window.scrollY)
  expect(Math.round(antes - (await barra.boundingBox())!.y)).toBe(Math.round(bajado))
})

test('#685 · la captura de la cédula va en su pestaña y abre primero si el expediente ya está aprobado', async ({ page }) => {
  await simular(page)
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('tab', { name: 'Expediente' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('heading', { name: 'Expediente', exact: true })).toBeVisible()

  await page.unrouteAll({ behavior: 'ignoreErrors' })
  await simular(page, [requisito('ESCRITURA', 'Escritura o título de propiedad', 'aprobado_manual')])
  await page.reload()
  await expect(page.getByRole('tab', { name: 'Captura de la cédula' })).toHaveAttribute('aria-selected', 'true')
})

test('#685 · el inicio del Gestor pone primero lo que vence y cuenta casos libres e identidades', async ({ page }) => {
  await simular(page)
  await page.route('https://api.open-meteo.com/**', (r) => r.fulfill({ json: { current: { temperature_2m: 27, weather_code: 3, is_day: 1 } } }))
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.goto('/personal')
  const tablero = page.getByRole('region', { name: 'Bandeja de trabajo' })
  await expect(tablero.getByRole('link', { name: /Casos libres/ })).toContainText('1')
  await expect(tablero.getByRole('link', { name: /Identidades por validar/ })).toContainText('1')
  const titulos = await tablero.getByRole('heading', { level: 2 }).allTextContents()
  expect(titulos[0]).toBe('Vencen pronto o ya vencieron')
  // «Mis casos» por plazo: el vencido va antes que el de 9 días.
  const mios = tablero.locator('section', { has: page.getByRole('heading', { name: 'Mis casos abiertos' }) })
  const folios = await mios.getByRole('link', { name: /^CAT-/ }).allTextContents()
  expect(folios.indexOf('CAT-2026-000683')).toBeLessThan(folios.indexOf('CAT-2026-000682'))
})

test('#685 · cada identidad dice su estado y cuándo la mandó', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/identidades')
  const tarjeta = page.getByRole('button', { name: /DEMO CIU/ })
  await expect(tarjeta).toContainText('En revisión')
  await expect(tarjeta).toContainText('Enviada el')
})

test('#685 · a 1280 px el menú «Agregar predios» del ciudadano cabe en la ventana', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.route('**/api/v1/**', (r) => r.fulfill({ json: [] }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] },
  }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  const menu = page.locator('details[open]', { has: page.getByText('Agregar predios', { exact: true }) }).locator(':scope > div')
  const caja = (await menu.boundingBox())!
  expect(caja.x).toBeGreaterThanOrEqual(0)
  expect(caja.x + caja.width).toBeLessThanOrEqual(1280)
  expect(caja.y).toBeGreaterThanOrEqual(0)
})

test('el historial largo muestra los 5 pasos más recientes y despliega los anteriores', async ({ page }) => {
  await simular(page)
  const movimientos = Array.from({ length: 6 }, (_, i) => ({
    tipo: i % 2 ? 'soltar' : 'tomar', por: gestor.nombre, de: null, a: gestor.nombre, motivo: i % 2 ? 'Se cubre otra zona' : null,
    creado_en: `2026-12-0${i + 2}T11:00:00Z`,
  }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, movimientos } }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const historial = page.locator('section', { has: page.getByRole('heading', { name: 'Historial', exact: true }) })
  // 2 estados del trámite + 6 movimientos del caso = 8 pasos: se ven los 5 más recientes.
  await expect(historial.getByRole('listitem')).toHaveCount(5)
  await expect(historial.getByText('Recibido', { exact: true })).toHaveCount(0)
  const ver = historial.getByRole('button', { name: 'Ver los 3 pasos anteriores' })
  await expect(ver).toHaveAttribute('aria-expanded', 'false')
  await ver.click()
  await expect(historial.getByRole('listitem')).toHaveCount(8)
  await expect(historial.getByText('Recibido', { exact: true })).toBeVisible()
  await historial.getByRole('button', { name: 'Ver solo los más recientes' }).click()
  await expect(historial.getByRole('listitem')).toHaveCount(5)
  // #1044: en una tarjeta angosta (texto grande, columna estrecha) el botón no se sale de ella.
  await historial.evaluate((n) => { n.style.width = '180px' })
  const boton = (await historial.getByRole('button', { name: 'Ver los 3 pasos anteriores' }).boundingBox())!
  const tarjeta = (await historial.boundingBox())!
  expect(boton.x + boton.width).toBeLessThanOrEqual(tarjeta.x + tarjeta.width)
})

test('al rechazar un documento, las sugerencias llenan el motivo, se editan y no borran lo escrito', async ({ page }) => {
  await simular(page)
  let cuerpo: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/*/revision`, (r) => {
    cuerpo = r.request().postDataJSON()
    return r.fulfill({ json: detalle([requisito('ESCRITURA', 'Escritura o título de propiedad', 'rechazado')]) })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Rechazar Escritura' }).click()
  const dialogo = page.getByRole('dialog')
  const motivo = dialogo.getByLabel('Motivo')
  await expect(dialogo).toContainText('El trámite sigue abierto')
  await dialogo.getByRole('button', { name: 'La escritura es de otro predio.' }).click()
  await expect(motivo).toHaveValue('La escritura es de otro predio.')
  await expect(motivo).toBeFocused()
  // Otra sugerencia cambia a la anterior; sobre un texto propio, se suma.
  await dialogo.getByRole('button', { name: 'Al documento le faltan páginas.' }).click()
  await expect(motivo).toHaveValue('Al documento le faltan páginas. Súbelo completo.')
  await motivo.fill('Falta la hoja 3.')
  await dialogo.getByRole('button', { name: 'El archivo no se lee bien.' }).click()
  await expect(motivo).toHaveValue('Falta la hoja 3. El archivo no se lee bien. Súbelo más claro y completo.')
  // El diálogo cabe en la pantalla, sin desplazarse de lado.
  expect(await dialogo.evaluate((n) => n.scrollWidth - n.clientWidth)).toBeLessThanOrEqual(1)
  await dialogo.getByRole('button', { name: 'Rechazar', exact: true }).click()
  await expect(dialogo).toHaveCount(0)
  expect(cuerpo).toMatchObject({ aprobar: false, motivo: 'Falta la hoja 3. El archivo no se lee bien. Súbelo más claro y completo.' })
})

test('al rechazar el trámite, el diálogo dice cuándo conviene y da motivos', async ({ page }) => {
  await simular(page)
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Rechazar trámite' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Rechazar en definitiva' })
  await expect(dialogo).toContainText('Si falta o está mal un documento, recházalo en el expediente o pídelo')
  await dialogo.getByRole('button', { name: 'El trámite está duplicado' }).click()
  await expect(dialogo.getByLabel('Motivo')).toHaveValue('El trámite está duplicado: ya hay otro igual para este predio.')
})

test('#1076 · el encabezado muestra la cuenta sin el ícono de una foto vacía', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/bandeja')
  const cuenta = page.locator('[data-slot=cuenta]')
  await expect(cuenta).toContainText('Gestor de casos')
  // El único ícono es el de cerrar sesión.
  await expect(cuenta.locator('svg')).toHaveCount(1)
  await expect(cuenta.getByRole('button', { name: 'Cerrar sesión' })).toBeVisible()
})
