import AxeBuilder from '@axe-core/playwright'
import { desgloseDerechos } from './desglose-pago'
import { expect, test, type Page } from '@playwright/test'

// Accesibilidad del personal con axe, WCAG 2.1 AA, en los dos temas: bandeja del Gestor y del Director con casos,
// el caso abierto por el Gestor, los cobros de un movimiento (propuesta y autorización), la conciliación de pagos y
// la emisión de una cédula. API simulada (page.route).

const FOLIO_CEDULA = 'CAT-2026-000888'
const FOLIO_ALTA = 'CAT-2026-000777'
const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070d'

const sesion = (rol: string, permisos: string[]) => ({ rol, nombre: `Demo ${rol}`, elevada: true, segundo_factor: true, tiene_efirma: false, permisos })
const gestor = sesion('GES', ['tramite:ver:todos', 'documento:revisar:todos', 'cedula:editar:todos', 'cobro:proponer:todos'])
const director = sesion('DIR', ['tramite:ver:todos', 'caso:reasignar:todos', 'cedula:firmar:todos', 'cobro:autorizar:todos'])
const conciliador = sesion('DIR', ['pago:conciliar:todos', 'pago:resolver:todos', 'recibo:cancelar:todos'])

// ---------------------------------------------------------------------
//  Datos simulados
// ---------------------------------------------------------------------

const renglon = (folio: string, tipo: string, estado: string, extra: object = {}) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-12-09T09:00:00Z',
  fecha_limite: '2026-12-31',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  asignado: 'DEMO GES',
  dias_habiles: 10,
  orden: null,
  mio: true,
  ...extra,
})
const bandejaGestor = [
  renglon('CAT-2026-000901', 'alta', 'por_autorizar', { orden: { id: 1, estado: 'abierta' } }),
  renglon('CAT-2026-000902', 'subdivision', 'por_autorizar', { orden: { id: 2, estado: 'por_autorizar' } }),
  renglon('CAT-2026-000903', 'cedula', 'pagado', { devolucion: 'Falta un demérito por esquina', dias_habiles: 2 }),
  renglon('CAT-2026-000904', 'baja', 'en_revision', { asignado: null, mio: false, dias_habiles: -1 }),
]
const bandejaDirector = [
  renglon('CAT-2026-000905', 'cedula', 'por_autorizar', { mio: false }),
  renglon('CAT-2026-000906', 'no_adeudo', 'por_autorizar', { mio: false, dias_habiles: 0 }),
  renglon('CAT-2026-000907', 'alta', 'por_autorizar', { mio: false, orden: { id: 3, estado: 'por_autorizar' } }),
]

const documento = (id: number, estado: string, motivo: string | null = null) => ({
  id,
  estado,
  mime: 'application/pdf',
  bytes: 120_000,
  motivo_rechazo: motivo,
  subido_en: '2026-12-09T15:05:00Z',
})
const tramite = (folio: string, tipo: string, estado: string) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-12-09T09:00:00Z',
  fecha_limite: '2026-12-31',
  titular: 'DEMO CIU',
  clave: tipo === 'cedula' ? '0104000010100100200006' : null,
  direccion: 'Benito Juárez 102',
  asignado: 'DEMO GES',
  mio: true,
  dias_habiles: 10,
  gestor: 'DEMO GES',
  director: null,
  eventos: [
    { de: null, a: 'recibido', motivo: null, creado_en: '2026-12-09T09:00:00Z', quien: 'Solicitante' },
    { de: 'recibido', a: 'en_revision', motivo: null, creado_en: '2026-12-09T10:00:00Z', quien: 'Solicitante' },
    ...(estado === 'por_autorizar' ? [{ de: 'en_revision', a: 'por_autorizar', motivo: null, creado_en: '2026-12-09T12:00:00Z', quien: 'DEMO GES' }] : []),
  ],
  requisitos: [
    { clave: 'ESCRITURA', nombre: 'Escritura pública', obligatorio: true, condicion: null, documento: documento(7, estado === 'en_revision' ? 'en_revision_manual' : 'aprobado_manual') },
    { clave: 'PREDIAL', nombre: 'Recibo de predial', obligatorio: true, condicion: null, documento: documento(8, 'aprobado_manual') },
    { clave: 'PODER', nombre: 'Carta poder', obligatorio: false, condicion: 'Si lo tramita otra persona', documento: null },
  ],
})

const caso = {
  asignado: 'DEMO GES',
  mio: true,
  motivo_cambio: null,
  porcentaje: null,
  transmite: null,
  clave_solicitada: null,
  causa_baja: null,
  falta_aceptar: false,
  visitas: [],
  tipos_documento: [{ clave: 'CROQUIS', nombre: 'Croquis' }],
  devolucion: null,
  movimientos: [
    { tipo: 'tomar', de: null, a: 'DEMO GES', por: 'DEMO GES', motivo: null, creado_en: '2026-12-09T10:30:00Z' },
    { tipo: 'devolver', de: null, a: 'DEMO GES', por: 'Dora Directora', motivo: 'Falta un demérito por esquina', creado_en: '2026-12-09T15:00:00Z' },
    { tipo: 'reenviar', de: null, a: 'DEMO GES', por: 'DEMO GES', motivo: null, creado_en: '2026-12-09T16:00:00Z' },
  ],
}
const revisiones = [
  { documento_id: 8, clave: 'PREDIAL', decision: 'aprueba', motivo: null, revisor: 'DEMO GES', revisado_en: '2026-12-09T11:00:00Z' },
]

const captura = (editable: boolean) => ({
  capturada: true,
  editable,
  enviable: false,
  tipo_predio: 'urbano',
  datos: {
    uso: 'habitacional',
    estado_fisico: 'construido',
    tipo_suelo: null,
    coeficientes: [5],
    construcciones: [{ id: 1, tipologia_id: 3, estado: 'bueno', terminacion: 'obra_negra', anio: 1992, area_m2: 307.57, niveles: 2 }],
  },
  avaluo: { terreno: '271950.00', construcciones: '1291794.00', total: '1563744.00', provisional: false },
  coeficientes: [
    { id: 5, nombre: 'Topografía: pendiente fuerte', factor: 0.85 },
    { id: 6, nombre: 'Esquina: comercial', factor: 1.15 },
  ],
  tipologias: [{ id: 3, nombre: 'Habitacional popular', valor_m2: '4200.00' }],
  conservaciones: [
    { clave: 'bueno', nombre: 'Bueno' },
    { clave: 'regular', nombre: 'Regular' },
  ],
  terminaciones: [
    { clave: 'terminada', nombre: 'Terminada' },
    { clave: 'obra_negra', nombre: 'Obra negra' },
  ],
})

const pago = {
  exento: false,
  ...desgloseDerechos('969.98'),
  conceptos: [{ descripcion: 'Cédula catastral', monto: '969.98' }],
  orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
  cargos: [],
  recibo: { folio: 'REC-2026-0000001', uuid: UUID, cancelado: false },
}
const tarifasVigentes = {
  elementos: [{ tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }],
  total: 1,
}

const tarifasCobro = [
  { tarifa_id: 11, concepto: 'Plano catastral', monto: '500.00', por_unidad: false },
  { tarifa_id: 12, concepto: 'Plano: cada 100 m² adicionales', monto: '50.00', por_unidad: true },
]
const cobrosGestor = {
  listo: true,
  tarifas: tarifasCobro,
  avisos: [],
  propuesta: null,
  sugerencia: {
    superficie_declarada_m2: '1250.00',
    renglones: [
      { tarifa_id: 11, cantidad: 1, importe: '500.00' },
      { tarifa_id: 12, cantidad: 3, importe: '150.00' },
    ],
    total: '650.00',
  },
}
const cobrosDirector = {
  listo: false,
  tarifas: tarifasCobro,
  ot_id: 1,
  avisos: [{ clave: 'superficie', mensaje: 'El lote trazado mide 1,208.33 m², 9.8 veces los 123.00 m² de la escritura. Revisa el trazo antes de autorizar.' }],
  propuesta: {
    estado: 'por_autorizar',
    monto: '650.00',
    conceptos: [
      { descripcion: 'Plano catastral', monto: '500.00' },
      { descripcion: 'Plano: cada 100 m² adicionales × 3', monto: '150.00' },
    ],
    observaciones: null,
  },
}

const reporte = {
  cargos_abiertos: 3,
  siguiente: '2026-12-11T09:00:00Z',
  cancelaciones: ['REC-2026-0000451'],
  discrepancias: [
    { pago_id: 1, folio: 'CAT-2026-000123', openpay_id: 'trzjaozcik8msyqshka4', metodo: 'card', monto: '1000.00', monto_orden: '969.98', completado_en: '2026-12-08T17:00:00Z', motivo: 'El cobro no coincide con la orden', propuesta: 'Devolver $30.02 en el panel de Openpay', requiere_confirmar_devolucion: false },
    { pago_id: 2, folio: 'CAT-2026-000124', openpay_id: 'tr4b3c2d1e0f9g8h7i6j', metodo: 'bank_account', monto: '969.98', monto_orden: '969.98', completado_en: null, motivo: 'Pagado después de vencer la orden', propuesta: null, requiere_confirmar_devolucion: false },
  ],
}
const recibo = {
  folio: 'REC-2026-0000451',
  folio_tramite: 'CAT-2026-000123',
  monto: '969.98',
  emitido_en: '2026-11-13T10:00:00Z',
  estado: 'vigente',
  cancelado_en: null,
  motivo_cancelacion: null,
  cancelacion_pedida: 'Cobro duplicado',
}

const noEncontrado = { status: 404, contentType: 'application/problem+json', json: { type: 'no-encontrado', title: 'No encontrado', status: 404 } }

async function simularApi(page: Page, actual: object, { bandeja = bandejaGestor, estado = 'en_revision' } = {}) {
  // Primero el comodín: Playwright prueba las rutas de la última a la primera.
  await page.route('**/api/v1/**', (r) => r.fulfill(noEncontrado))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/tramites?*', (r) => r.fulfill({ json: { elementos: bandeja, total: bandeja.length } }))
  await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [{ id: 7, nombre: 'Gema Gestora', abiertos: 2 }, { id: 8, nombre: 'Rosa Relevo', abiertos: 5 }] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifasVigentes }))
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: reporte }))
  await page.route('**/api/v1/recibos-oficiales/**', (r) => r.fulfill({ json: recibo }))
  for (const [folio, tipo] of [[FOLIO_CEDULA, 'cedula'], [FOLIO_ALTA, 'alta']]) {
    const base = `**/api/v1/tramites/${folio}`
    await page.route(base, (r) => r.fulfill({ json: tramite(folio, tipo, estado) }))
    await page.route(`${base}/caso`, (r) => r.fulfill({ json: caso }))
    await page.route(`${base}/documentos/revisiones`, (r) => r.fulfill({ json: revisiones }))
    await page.route(`${base}/captura`, (r) => r.fulfill({ json: captura(estado === 'en_revision') }))
    await page.route(`${base}/pago`, (r) => r.fulfill({ json: pago }))
    await page.route(`${base}/recibos`, (r) => r.fulfill({ json: [] }))
    await page.route(`${base}/cobros**`, (r) => r.fulfill({ json: actual === director ? cobrosDirector : cobrosGestor }))
  }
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

const fila = (page: Page, folio: string) => page.getByRole('row').filter({ hasText: folio })

for (const tema of ['claro', 'oscuro'] as const) {
  test(`Accesibilidad · Bandeja del Gestor con casos, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, gestor)
    await page.goto('/personal/bandeja')
    await expect(page.getByRole('table', { name: 'Bandeja de trámites' })).toBeVisible({ timeout: 15_000 })
    await expect(fila(page, 'CAT-2026-000903')).toContainText('Devuelto por el Director')
    await revisar(page)
  })

  test(`Accesibilidad · Caso de la bandeja abierto por el Gestor, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, gestor)
    await page.goto(`/personal/bandeja/${FOLIO_CEDULA}`)
    await expect(page.getByRole('heading', { name: 'Expediente' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Motivo: Falta un demérito por esquina')).toBeVisible()
    // #685: la captura va en su propia pestaña, junto al expediente.
    await page.getByRole('tab', { name: 'Captura de la cédula' }).click()
    await expect(page.getByRole('button', { name: 'Guardar captura' })).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Bandeja del Director con casos por autorizar, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director, { bandeja: bandejaDirector })
    await page.goto('/personal/bandeja')
    await expect(page.getByRole('table', { name: 'Bandeja de trámites' })).toBeVisible({ timeout: 15_000 })
    await expect(fila(page, 'CAT-2026-000907')).toContainText('Plano por autorizar')
    await expect(page.getByLabel('Gestor')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Cobros que propone el Gestor con la sugerencia, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, gestor)
    await page.goto(`/personal/bandeja/${FOLIO_ALTA}`)
    await expect(page.getByText('Total sugerido $650.00')).toBeVisible({ timeout: 15_000 })
    await page.getByRole('button', { name: 'Usar sugerencia' }).click()
    await expect(page.getByLabel(/cada 100 m²/)).toHaveValue('3')
    await revisar(page)
  })

  test(`Accesibilidad · Cobros propuestos que autoriza el Director, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director, { estado: 'por_autorizar' })
    await page.goto(`/personal/bandeja/${FOLIO_ALTA}`)
    await expect(page.getByRole('button', { name: 'Autorizar' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('button', { name: 'Devolver' })).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Conciliación de pagos con discrepancias y una cancelación pedida, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, conciliador)
    await page.goto('/personal/conciliacion')
    await expect(page.getByRole('heading', { name: 'Conciliación de pagos' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Devolver $30.02 en el panel de Openpay', { exact: false })).toBeVisible()
    await expect(page.getByText('REC-2026-0000451').first()).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Emisión de la cédula por el Director, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page, director, { estado: 'por_autorizar' })
    await page.goto(`/personal/bandeja/${FOLIO_CEDULA}`)
    await expect(page.getByRole('button', { name: 'Firmar y emitir' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Habitacional popular').first()).toBeVisible()
    await revisar(page)
  })
}
