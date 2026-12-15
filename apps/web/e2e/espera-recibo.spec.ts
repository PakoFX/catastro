import { expect, test, type Page } from '@playwright/test'
import { desgloseDerechos } from './desglose-pago'

import { sinBrincos } from './sinBrincos'

// Pago confirmado pero el recibo oficial no llega (llave de firma faltante, worker apagado…): la página pregunta
// cada 3 s solo durante ~2 minutos, luego deja de preguntar y ofrece «Volver a consultar». Reloj simulado.

const FOLIO = 'CAT-2026-000006'
const sesion = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['pago:pagar:propios', 'tramite:solicitar:propios'] }
const detalle = {
  folio: FOLIO,
  tipo: 'cedula',
  estado: 'por_autorizar',
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  eventos: [{ de: 'pagado', a: 'por_autorizar', motivo: null, creado_en: '2026-11-13T10:00:00Z' }],
  requisitos: [],
}
const pagadoSinRecibo = {
  exento: false,
  ...desgloseDerechos('969.98'),
  conceptos: [{ descripcion: 'Cédula catastral', monto: '969.98' }],
  orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
  cargos: [],
  recibo: { folio: 'REC-2026-0000450', uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d', cancelado: false },
  confirmacion: { metodo: 'bank_account', monto: '969.98', completado_en: null, recibo: null },
}
const recibo = { folio: 'REC-2026-0000452', uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d', cancelado: false }

/** API simulada; `consultas()` dice cuántas veces se pidió el pago y `llegaRecibo()` hace que ya venga. */
async function simularApi(page: Page) {
  let n = 0
  let conRecibo = false
  await page.route('https://js.openpay.mx/**', (r) => r.abort())
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { mio: false, falta_aceptar: false, visitas: [], tipos_documento: [] } }),
  )
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({
    json: { elementos: [{ tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }], total: 1 },
  }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => {
    n++
    return r.fulfill({
      json: conRecibo ? { ...pagadoSinRecibo, recibo, confirmacion: { ...pagadoSinRecibo.confirmacion, recibo } } : pagadoSinRecibo,
    })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  return { consultas: () => n, llegaRecibo: () => (conRecibo = true) }
}

/** Adelanta el reloj de 3 en 3 s dejando que cada respuesta llegue (de golpe, React Query junta las consultas). */
async function avanzar(page: Page, ms: number) {
  for (let t = 0; t < ms; t += 3_000) {
    await page.clock.runFor(3_000)
    await new Promise((r) => setTimeout(r, 40))
  }
}

for (const [pantalla, ruta] of [
  ['página de pago', `/mis-tramites/${FOLIO}/pago`],
  ['expediente', `/mis-tramites/${FOLIO}`],
] as const) {
  test(`${pantalla} · el recibo que no llega deja de consultarse a los 2 minutos sin mover nada`, async ({ page }) => {
    await page.clock.install()
    const api = await simularApi(page)
    await page.goto(ruta)
    await expect(page.getByText('Generando tu recibo oficial…')).toBeVisible()
    const aviso = page.getByRole('status').filter({ hasText: 'Pago confirmado' })
    await expect(aviso).toBeVisible()
    await expect(page.locator('[data-slot="pago-confirmado"]')).not.toContainText(pagadoSinRecibo.recibo.folio)

    // Antes del tope sigue preguntando cada 3 s.
    const antes = api.consultas()
    await avanzar(page, 30_000)
    expect(api.consultas()).toBeGreaterThan(antes + 5)

    // Al pasar el tope: mismo aviso, del mismo alto, con otro texto y el botón en el lugar de «Generando…».
    await sinBrincos(page, { aviso: page.locator('[data-slot="pago-confirmado"]') }, async () => {
      await avanzar(page, 96_000)
      await expect(page.getByText('Tu pago ya quedó. El recibo está tardando.')).toBeVisible()
    })
    const volver = page.getByRole('button', { name: 'Volver a consultar' })
    await expect(volver).toBeVisible()
    await expect(page.getByText('Generando tu recibo oficial…')).toHaveCount(0)

    // Ya no pregunta más.
    const alTope = api.consultas()
    await avanzar(page, 60_000)
    expect(api.consultas()).toBe(alTope)

    // «Volver a consultar» pregunta de nuevo y, si ya está, aparece el recibo.
    api.llegaRecibo()
    await volver.click()
    await expect(page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' })).toHaveAttribute('download', `${recibo.folio}.pdf`)
    await expect(aviso).toBeVisible()
  })
}

test('el botón «Volver a consultar» mide lo mismo que el renglón «Generando…»', async ({ page }) => {
  await page.clock.install()
  await simularApi(page)
  await page.goto(`/mis-tramites/${FOLIO}/pago`)
  const generando = page.getByText('Generando tu recibo oficial…')
  await expect(generando).toBeVisible()
  const alto = (await generando.boundingBox())!.height
  await page.clock.runFor(125_000)
  const volver = page.getByRole('button', { name: 'Volver a consultar' })
  await expect(volver).toBeVisible()
  expect((await volver.boundingBox())!.height).toBe(alto)
})
