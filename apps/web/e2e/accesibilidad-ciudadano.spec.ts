import AxeBuilder from '@axe-core/playwright'
import { desgloseDerechos } from './desglose-pago'
import { expect, test, type Page } from '@playwright/test'

// EQ-3: accesibilidad (WCAG 2.1 AA con axe) en los dos temas de las pantallas del ciudadano que no cubre
// accesibilidad-predios: Mis trámites (lista y seguimiento), iniciar un trámite (elegir el predio y subir documentos)
// y el pago con sus tres métodos. API simulada (page.route).

const ciudadano = {
  rol: 'CIU',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios', 'pago:pagar:propios', 'documento:subir:propios'],
}
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0060d'
const CLAVE = '0104000010100100700001'
const EMITIDO = 'CAT-2026-000606'
const RECIBIDO = 'CAT-2026-000292'
const POR_PAGAR = 'CAT-2026-000005'

const tarifas = {
  elementos: [
    { tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
    { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '350.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
  ],
  total: 2,
}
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
const mio = {
  uuid: A,
  clave: CLAVE,
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
}
const resumen = (folio: string, tipo: string, estado: string, dias: number | null) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-04',
  dias_habiles: dias,
  titular: 'DEMO CIU',
  clave: CLAVE,
  direccion: 'Hidalgo 12',
  predio_uuid: A,
})
const detalle = (folio: string, tipo: string, estado: string, extra: object = {}) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-04',
  titular: 'DEMO CIU',
  clave: CLAVE,
  direccion: 'Hidalgo 12',
  eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-11-13T09:23:35Z', quien: 'Solicitante' }],
  requisitos: [],
  ...extra,
})
const documento = (id: number, estado: string, motivo: string | null = null) =>
  ({ id, estado, mime: 'application/pdf', bytes: 1200, motivo_rechazo: motivo, subido_en: '2026-11-13T10:05:00Z' })
const requisito = (clave: string, nombre: string, obligatorio: boolean, doc: object | null) => ({ clave, nombre, obligatorio, condicion: null, documento: doc })

const tramites: Record<string, object> = {
  [EMITIDO]: detalle(EMITIDO, 'no_adeudo', 'emitido', {
    eventos: [
      { de: null, a: 'recibido', motivo: null, creado_en: '2026-11-13T09:23:35Z', quien: 'Solicitante' },
      { de: 'recibido', a: 'en_revision', motivo: null, creado_en: '2026-11-13T10:00:00Z', quien: 'Sistema' },
      { de: 'en_revision', a: 'por_pagar', motivo: null, creado_en: '2026-11-14T10:00:00Z', quien: 'Gestor de casos' },
      { de: 'pagado', a: 'emitido', motivo: null, creado_en: '2026-11-15T10:00:00Z', quien: 'Director' },
    ],
    requisitos: [requisito('INE', 'Identificación oficial', true, documento(1, 'aprobado_manual'))],
  }),
  [RECIBIDO]: detalle(RECIBIDO, 'cedula', 'recibido', {
    cancelacion: { puede: true, hasta: null, motivo: null },
    requisitos: [
      requisito('INE', 'Identificación oficial', true, null),
      requisito('ESCRITURA', 'Escritura del predio', true, documento(2, 'rechazado', 'El documento no se lee')),
      requisito('CARTA_PODER', 'Carta poder', false, null),
    ],
  }),
  [POR_PAGAR]: detalle(POR_PAGAR, 'cedula', 'por_pagar'),
}
const pago = (folio: string) => folio === EMITIDO
  ? {
    exento: false,
    ...desgloseDerechos('350.00'),
    conceptos: [{ descripcion: 'Constancia de no adeudo', monto: '350.00' }],
    orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
    cargos: [],
    recibo: { folio: 'REC-2026-0000606', uuid: UUID, cancelado: false },
  }
  : { exento: false, ...desgloseDerechos('969.98'), conceptos: [{ descripcion: 'Cédula catastral', monto: '969.98' }], orden: null, cargos: [], recibo: null }

async function simularApi(page: Page) {
  await page.route('https://js.openpay.mx/**', (r) => r.abort())
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifas }))
  await page.route('**/api/v1/tramites/mios?**', (r) =>
    r.fulfill({
      json: {
        elementos: [
          resumen(RECIBIDO, 'cedula', 'recibido', 5),
          resumen(POR_PAGAR, 'cedula', 'por_pagar', 0),
          resumen('CAT-2026-000101', 'no_adeudo', 'observaciones', -2),
          resumen(EMITIDO, 'no_adeudo', 'emitido', null),
          // #1069: un renglón por cada estado, para revisar el contraste de todos los chips.
          ...['en_revision', 'pagado', 'por_autorizar', 'rechazado', 'vencido', 'cancelado'].map((estado, i) =>
            resumen(`CAT-2026-00020${i}`, 'cedula', estado, ['vencido', 'cancelado', 'rechazado'].includes(estado) ? null : 4)),
        ],
        total: 10,
      },
    }),
  )
  for (const folio of [EMITIDO, RECIBIDO, POR_PAGAR]) {
    await page.route(`**/api/v1/tramites/${folio}`, (r) => r.fulfill({ json: tramites[folio] }))
    await page.route(`**/api/v1/tramites/${folio}/caso`, (r) => r.fulfill({ json: caso }))
    await page.route(`**/api/v1/tramites/${folio}/pago`, (r) => r.fulfill({ json: pago(folio) }))
    await page.route(`**/api/v1/tramites/${folio}/recibos`, (r) => r.fulfill({ json: [] }))
    await page.route(`**/api/v1/tramites/${folio}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  }
  await page.route(`**/api/v1/tramites/${EMITIDO}/documento-emitido`, (r) =>
    r.fulfill({ json: { folio: 'CNA-2026-000606', uuid: UUID, vigente_hasta: '2027-01-14', estado: 'vigente' } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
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
  test(`Accesibilidad · Mis trámites con cada estado, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto('/mis-tramites')
    await expect(page.getByRole('link', { name: EMITIDO })).toBeVisible({ timeout: 15_000 })
    await revisar(page)
    // #1069: Emitido y Pagado ya no se ven iguales.
    const fondo = (texto: string) => page.getByText(texto, { exact: true }).first().evaluate((n) => getComputedStyle(n).backgroundColor)
    expect(await fondo('Emitido')).not.toBe(await fondo('Pagado'))
  })

  test(`Accesibilidad · Seguimiento de un trámite emitido, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-tramites/${EMITIDO}`)
    await expect(page.getByText('por Director', { exact: true })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' })).toHaveAttribute('download', 'REC-2026-0000606.pdf')
    await revisar(page)
  })

  test(`Accesibilidad · Iniciar trámite: elegir el predio, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-predios?tipo=cedula&predio=${A}`)
    await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Cédula catastral' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('region', { name: 'Acciones del predio seleccionado' })).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Iniciar trámite: subir documentos con uno rechazado, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-tramites/${RECIBIDO}`)
    await expect(page.getByRole('heading', { name: 'Expediente' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('El documento no se lee')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Iniciar trámite: diálogo de la INE, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-tramites/${RECIBIDO}`)
    await page.getByRole('button', { name: 'Subir Identificación oficial' }).click({ timeout: 15_000 })
    const dialogo = page.getByRole('dialog')
    await expect(dialogo).toBeVisible()
    // Se espera a que termine la animación de entrada: a media opacidad axe mide un contraste que no es el final.
    await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished)))
    await revisar(page)
  })

  test(`Accesibilidad · Pago con tarjeta y errores del formulario, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-tramites/${POR_PAGAR}/pago`)
    await expect(page.getByRole('radio', { name: /Efectivo en tienda/ })).toBeVisible({ timeout: 15_000 })
    await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
    await expect(page.getByText('Número de tarjeta incompleto')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Pago por SPEI y en tienda, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/mis-tramites/${POR_PAGAR}/pago`)
    await page.getByRole('radio', { name: /Transferencia SPEI/ }).check({ timeout: 15_000 })
    await revisar(page)
    await page.getByRole('radio', { name: /Efectivo en tienda/ }).check()
    await revisar(page)
  })
}
