import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// Accesibilidad del área 3 (mapa y cartografía) con axe, WCAG 2.1 AA, en los dos temas: visor municipal con ficha y
// búsqueda, editor de trazos validando, zonas y valores con una propuesta de cada estado, y estadísticas.
// API simulada (page.route); las teselas y Martin responden vacío.

const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const B = '01a1d405-582f-7a5c-aa4b-0cc1dec0070b'

const director = {
  rol: 'DIR',
  elevada: true,
  segundo_factor: true,
  tiene_efirma: false,
  permisos: ['predio:ver:todos', 'estadistica:ver:todos', 'valor:proponer:todos', 'valor:autorizar:todos', 'tramite:ver:todos'],
}
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:trazar:ot'] }

// ---------------------------------------------------------------------
//  Datos simulados
// ---------------------------------------------------------------------

const ficha = {
  uuid: A,
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: false,
  propio: true,
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '1379.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
}
const historial = {
  duenos: [{ nombre: 'DEMO CIU', porcentaje: '100.00', desde: '2024-05-01', hasta: null, folio: 'CAT-2024-000123' }],
  movimientos: [{ tipo: 'cambio_propietario', estado: 'emitido', rol: 'objeto', solicitado_en: '2024-04-01T16:00:00Z', resuelto_en: '2024-05-01T18:00:00Z', folio: 'CAT-2024-000123' }],
}
const buscado = (uuid: string, clave: string, calle: string) => ({ uuid, clave, colonia: 'Centro', calle_frente: calle, numero_postal: '12', titular: 'DEMO CIU', uso: 'habitacional', estado: 'activo' })

const anillo = [
  [-94.4587, 18.1451],
  [-94.4586, 18.1451],
  [-94.4586, 18.145],
  [-94.4587, 18.145],
]
const orden = {
  id: 42,
  estado: 'en_trazo',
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
const lote = { valida: true, area_m2: '198.40', dentro_municipio: true, manzana: '001', traslape: null }
const valida = { ...lote, referencia_m2: '200.00', problema: null, dentro_origen: null, cuadra: null, lotes: [lote] }

const propuesta = (id: number, estado: string, decision: string | null) => ({
  id,
  tipo: 'valor_tipologia',
  descripcion: `Habitacional popular: $${1500 + id * 100}.00 por m²`,
  motivo: 'Actualización de la tabla de valores 2027',
  desde: '2027-01-01',
  afectados: 1200 * id,
  estado,
  motivo_decision: decision,
  mia: id % 2 === 0,
  propuesta_en: '2026-12-01T16:00:00Z',
})
const propuestas = [
  propuesta(1, 'por_autorizar', null),
  propuesta(2, 'aprobada', 'Conforme al dictamen'),
  propuesta(3, 'devuelta', 'Falta el dictamen de la colonia'),
  propuesta(4, 'rechazada', 'Fuera de la tabla autorizada'),
]
const catalogo = {
  colonias: [{ id: 1, nombre: 'Centro', detalle: null }],
  tipologias: [{ id: 1, nombre: 'Habitacional popular', detalle: '$1,500.00 por m²' }],
  regiones: [{ id: 1, nombre: '001', detalle: 'urbana' }],
  servicios: ['agua_potable', 'drenaje'],
}

const servicios = ['Agua potable', 'Drenaje', 'Alumbrado', 'Pavimento', 'Energía eléctrica', 'Banquetas', 'Recolección de basura', 'Transporte público', 'Internet y telefonía']
const tablero = {
  predios: 5000,
  total_servicios: 9,
  umbral: 5,
  calles_bajo_umbral: 40,
  cobertura: servicios.map((nombre, i) => ({ servicio: `s${i}`, nombre, porcentaje: 90 - i })),
  colonias: ['Centro', 'Puerto México', 'Petrolera', 'Allende'].map((colonia, k) => ({ colonia, predios: 1250, porcentajes: servicios.map((_, i) => 98 - 12 * k - i) })),
  calles: Array.from({ length: 10 }, (_, i) => ({ calle: `Calle ${i + 1}`, colonia: 'Allende', predios: 20, servicios: 3 + Math.floor(i / 3) })),
}

async function simularApi(page: Page, sesion: object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/colonias', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route(`**/api/v1/predios/${A}/historial`, (r) => r.fulfill({ json: historial }))
  await page.route(`**/api/v1/predios/${A}/geometria`, (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No encontrado' } }))
  await page.route('**/api/v1/predios?**', (r) =>
    r.fulfill({ json: { elementos: [buscado(A, ficha.clave, 'Hidalgo'), buscado(B, '0104000010100100700002', 'Juárez')], total: 2 } }),
  )
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: orden }))
  await page.route('**/api/v1/ordenes-trabajo/42/validar', (r) => r.fulfill({ json: valida }))
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({ json: propuestas }))
  await page.route('**/api/v1/valores/catalogo', (r) => r.fulfill({ json: catalogo }))
  await page.route('**/api/v1/estadisticas/servicios**', (r) => r.fulfill({ json: tablero }))
}

/** Pone el tema antes de que cargue la app, como lo deja la barra de accesibilidad. */
const conTema = (page: Page, tema: 'claro' | 'oscuro') =>
  page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)

/** WCAG 2.1 A y AA. El lienzo del mapa (MapLibre) es una imagen: su texto alternativo lo da su región. */
async function revisar(page: Page) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).exclude('.maplibregl-canvas').analyze()
  const resumen = r.violations.map((v) => `${v.id}: ${v.help}\n  ${v.nodes.map((n) => n.target.join(' ')).join('\n  ')}`)
  expect(resumen, resumen.join('\n')).toEqual([])
}

for (const tema of ['claro', 'oscuro'] as const) {
  test(`Accesibilidad · Visor municipal con búsqueda y ficha, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director)
    await page.goto(`/personal/visor-catastral?predio=${A}`)
    await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible({ timeout: 15_000 })
    await page.getByRole('searchbox').fill('Hidalgo')
    await page.getByRole('button', { name: 'Buscar' }).click()
    await expect(page.getByText('Juárez', { exact: false }).first()).toBeVisible()
    await expect(page.getByText(ficha.clave).first()).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Editor de trazos con la validación en vivo, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, gestor)
    await page.goto('/personal/ordenes/42')
    await expect(page.getByRole('heading', { name: 'OT-2026-0042' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Dentro de la manzana 001')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Zonas y valores con una propuesta de cada estado, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director)
    await page.goto('/personal/valores')
    await expect(page.getByRole('heading', { name: 'Zonas y valores' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Rechazada').first()).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Estadísticas con el mapa de cobertura, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director)
    await page.goto('/personal/estadisticas')
    await expect(page.getByText('5,000')).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('heading', { name: 'Mapa de cobertura por colonia' })).toBeVisible()
    await revisar(page)
  })
}

test('KAT-10: el visor muestra carga, error, reintento y una ficha con cedula', async ({ page }, info) => {
  const telefono = info.project.name === 'telefono'
  await page.setViewportSize({ width: telefono ? 360 : 1280, height: 800 })
  await simularApi(page, director)
  await page.route(`**/api/v1/predios/${A}`, (peticion) => peticion.fulfill({
    json: { ...ficha, cedula_folio: 'CED-2026-000123', cedula_vence: '2099-01-01' },
  }))
  let responder = () => {}
  const espera = new Promise<void>((resolve) => { responder = resolve })
  let recuperado = false
  await page.route('**/api/v1/predios?**', async (peticion) => {
    await espera
    return recuperado ? peticion.fulfill({ json: { elementos: [], total: 0 } }) : peticion.fulfill({
      status: 500,
      contentType: 'application/problem+json',
      json: { type: 'error-prueba', title: 'Error al buscar predios', status: 500 },
    })
  })
  await page.goto(`/personal/visor-catastral?predio=${A}`)
  await expect(page.getByText(/CED-2026-000123/)).toBeVisible()
  await expect(page.getByText(/este predio a.n no tiene c.dula/i)).toHaveCount(0)
  if (telefono) {
    await page.getByText('Capas visuales', { exact: true }).first().click()
    await page.getByRole('checkbox', { name: 'Colonias' }).click({ trial: true })
    await page.getByText('Capas visuales', { exact: true }).first().click()
  }
  await page.getByRole('searchbox').fill('Hidalgo')
  await page.getByRole('button', { name: 'Buscar', exact: true }).click()
  await expect(page.getByText(/Buscando predios/)).toBeVisible()
  responder()
  await expect(page.getByRole('alert').filter({ hasText: 'Error al buscar predios' })).toBeVisible()
  recuperado = true
  await page.getByRole('button', { name: 'Reintentar' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'No se encontraron predios' })).toBeVisible()
})
