import { expect, test, type Page } from '@playwright/test'
import { desgloseDerechos } from './desglose-pago'

import { sinBrincos } from './sinBrincos'

// Tarea 6 de docs/pendientes.md (puntos 2 y 4 del profe): la línea del tiempo dice quién hizo
// cada paso y el personal ve al Gestor y a quien autorizó. API simulada, sin base.
const FOLIO = 'CAT-2026-000606'
const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0060d'

const pasos = [
  { de: null, a: 'recibido', creado_en: '2026-11-13T09:23:35Z' },
  { de: 'recibido', a: 'en_revision', creado_en: '2026-11-13T10:00:00Z' },
  { de: 'en_revision', a: 'por_pagar', creado_en: '2026-11-14T10:00:00Z' },
  { de: 'pagado', a: 'emitido', creado_en: '2026-11-15T10:00:00Z' },
]
const comoCiudadano = ['Solicitante', 'Sistema', 'Gestor de casos', 'Director']
const comoPersonal = ['Solicitante', 'Sistema', 'Ana Gestora Demo', 'Beto Director Demo']

const detalle = (quien: (string | null)[], responsables: { gestor: string | null; director: string | null }, estado = 'emitido') => ({
  folio: FOLIO,
  tipo: 'no_adeudo',
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-04',
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  eventos: pasos.map((p, i) => ({ ...p, motivo: null, quien: quien[i] })),
  requisitos: [],
  ...responsables,
})
const pago = {
  exento: false,
  ...desgloseDerechos('350.00'),
  conceptos: [{ descripcion: 'Constancia de no adeudo', monto: '350.00' }],
  orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
  cargos: [],
  recibo: { folio: 'REC-2026-0000606', uuid: UUID, cancelado: false },
}
const tarifas = {
  elementos: [{ tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '350.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }],
  total: 1,
}
const documento = { folio: 'CNA-2026-000606', uuid: UUID, vigente_hasta: '2027-01-14', estado: 'vigente' }
const caso = {
  asignado: null,
  mio: false,
  motivo_cambio: null,
  porcentaje: null,
  transmite: null,
  clave_solicitada: null,
  causa_baja: null,
  falta_aceptar: false,
  visitas: [],
  tipos_documento: [],
}

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] }
const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'cedula:firmar:todos'] }

/** Un renglón de la ficha (`<dt>` + `<dd>`) por su etiqueta exacta. */
const dato = (page: Page, etiqueta: string) =>
  page.locator('dl > div').filter({ has: page.locator('dt', { hasText: new RegExp(`^${etiqueta}$`) }) })

/** `respuesta()` se lee en cada petición: así una prueba puede cambiar lo que manda la API a media prueba. */
async function simularApi(page: Page, sesion: object, respuesta: () => object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: respuesta() }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: pago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documento-emitido`, (r) => r.fulfill({ json: documento }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifas }))
}

test('Tarea 6 · el ciudadano ve quién hizo cada paso por su rol, sin nombres del personal', async ({ page }) => {
  await simularApi(page, ciudadano, () => detalle(comoCiudadano, { gestor: null, director: null }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  // #994: lo que hizo el propio ciudadano dice «por ti».
  for (const quien of comoCiudadano) await expect(page.getByText(`por ${quien === 'Solicitante' ? 'ti' : quien}`, { exact: true })).toBeVisible()
  await expect(dato(page, 'Gestor')).toHaveCount(0)
  await expect(dato(page, 'Autorizó')).toHaveCount(0)
})

test('Tarea 6 · el personal ve el nombre de quien hizo cada paso, su Gestor y quien autorizó', async ({ page }) => {
  await simularApi(page, director, () => detalle(comoPersonal, { gestor: 'Ana Gestora Demo', director: 'Beto Director Demo' }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  for (const quien of comoPersonal) await expect(page.getByText(`por ${quien}`, { exact: true })).toBeVisible()
  await expect(dato(page, 'Gestor').locator('dd')).toHaveText('Ana Gestora Demo')
  await expect(dato(page, 'Autorizó').locator('dd')).toHaveText('Beto Director Demo')
})

test('Tarea 6 · el renglón de quién no mueve nada cuando el dato llega', async ({ page }) => {
  let conQuien = false
  await simularApi(page, ciudadano, () => detalle(conQuien ? comoCiudadano : pasos.map(() => null), { gestor: null, director: null }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Solicitado', { exact: true })).toBeVisible()
  await sinBrincos(
    page,
    {
      historial: page.getByRole('heading', { name: 'Historial' }),
      aNombreDe: page.getByText('A nombre de', { exact: true }),
      solicitado: page.getByText('Solicitado', { exact: true }),
    },
    async () => {
      conQuien = true
      await page.reload()
      await expect(page.getByText('por Director', { exact: true })).toBeVisible()
    },
  )
})

test('Tarea 6 · el renglón de quién autorizó está siempre y el Gestor no se repite: tomar el caso no mueve nada', async ({ page }) => {
  let tomado = false
  // Abierto («en revisión»): el panel Caso solo existe mientras el trámite no termina.
  await simularApi(page, director, () => detalle(comoPersonal, { gestor: tomado ? 'Ana Gestora Demo' : null, director: null }, 'en_revision'))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(dato(page, 'Autorizó').locator('dd')).toHaveText('—')
  // #685: abierto, quién lo lleva lo dice la barra del caso; los datos de la solicitud no lo repiten.
  await expect(dato(page, 'Gestor')).toHaveCount(0)
  await sinBrincos(
    page,
    {
      solicitado: page.getByText('Solicitado', { exact: true }),
      autorizo: dato(page, 'Autorizó'),
      caso: page.getByRole('heading', { name: 'Caso', exact: true }),
    },
    async () => {
      tomado = true
      await page.reload()
      await expect(dato(page, 'Autorizó').locator('dd')).toHaveText('—')
    },
  )
})

// #995: las revisiones de documentos del personal ya van dentro del historial, justo bajo el expediente.
for (const [quien, sesion, ruta, siguiente] of [['el ciudadano', ciudadano, `/mis-tramites/${FOLIO}`, 'Historial'], ['el Director', director, `/personal/bandeja/${FOLIO}`, 'Historial']] as const) {
  test(`#861 · a 1280 px ${quien} ve la distribución del expediente según su rol`, async ({ page }, info) => {
    test.skip(info.project.name === 'telefono', 'En teléfono es una sola columna, sin cambios')
    await page.setViewportSize({ width: 1280, height: 900 })
    await simularApi(page, sesion, () => detalle(comoCiudadano, { gestor: null, director: null }, 'en_revision'))
    await page.goto(ruta)
    const panel = (titulo: string) => page.getByRole('heading', { name: titulo, exact: true }).locator('..')
    await expect(panel('Historial')).toBeVisible()
    const expediente = (await panel('Expediente').boundingBox())!
    const historial = (await panel('Historial').boundingBox())!
    const datos = (await panel('Datos de la solicitud').boundingBox())!
    if (sesion === ciudadano) {
      expect(datos.x).toBe(expediente.x)
      expect(datos.y + datos.height).toBeLessThanOrEqual(expediente.y)
      expect(historial.x).toBeGreaterThan(expediente.x + expediente.width)
      return
    }
    // Columna ancha: expediente e historial, uno bajo otro con el espacio de siempre (antes quedaba un hueco).
    expect(historial.x).toBe(expediente.x)
    expect(historial.width).toBe(expediente.width)
    const despues = (await panel(siguiente).boundingBox())!
    expect(despues.x).toBe(expediente.x)
    expect(Math.round(despues.y - expediente.y - expediente.height)).toBe(24)
    // Columna angosta, a la derecha: los datos de la solicitud.
    expect(datos.x).toBeGreaterThan(expediente.x + expediente.width)
    expect(datos.width).toBeLessThan(expediente.width)
  })
}
