import { readFile } from 'node:fs/promises'
import { desgloseDerechos } from './desglose-pago'

import { expect, test, type Page } from '@playwright/test'

const FOLIO = 'CAT-2026-990001'
const EXPEDIENTE = `/mis-tramites/${FOLIO}`
const API = `/api/v1/tramites/${FOLIO}`
const reciente = { folio: 'REC-2026-0990002', emitido_en: '2026-12-08T18:00:00Z', estado: 'vigente', tipo_recibo: 'Derechos catastrales', pdf_disponible: true }
const cancelado = { ...reciente, folio: 'REC-2026-0990001', emitido_en: '2026-12-07T18:00:00Z', estado: 'cancelado' }
const sinPdf = { ...reciente, folio: 'REC-2026-0990000', emitido_en: '2026-12-06T18:00:00Z', pdf_disponible: false }
const pago = {
  exento: false, ...desgloseDerechos('500.00'), conceptos: [], cargos: [], recibo: null,
  orden: { estado: 'pagada', fecha_limite: '2026-12-09T00:00:00Z' },
}

async function simularExpediente(page: Page, estado = 'cancelado') {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] },
  }))
  await page.route(`**${API}`, (r) => r.fulfill({ json: {
    // Un trámite con recibos pasó por el pago (#921: sin él no se muestra el recuadro).
    folio: FOLIO, tipo: 'alta', estado, titular: 'DEMO CIU', requisitos: [],
    eventos: [{ de: 'por_pagar', a: 'pagado', motivo: null, creado_en: '2026-12-02T10:00:00Z', quien: 'Sistema' }],
    fecha_solicitud: '2026-12-01T09:23:35Z', fecha_limite: '2026-12-22',
  } }))
  await page.route(`**${API}/caso`, (r) => r.fulfill({
    json: { mio: false, falta_aceptar: false, visitas: [], tipos_documento: [] },
  }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({
    json: { elementos: [{ tipo_tramite: 'alta', concepto: 'Plano catastral', monto: '500.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }], total: 1 },
  }))
}

const zonaRecibos = (page: Page) => page.getByRole('heading', { name: 'Recibos oficiales', exact: true }).locator('..')

test('muestra el historial aunque el trámite ya no se pueda pagar y descarga cada PDF por su folio', async ({ page }) => {
  await simularExpediente(page)
  await page.route(`**${API}/recibos`, (r) => r.fulfill({ json: [reciente, cancelado, sinPdf] }))
  for (const recibo of [reciente, cancelado]) {
    await page.route(`**${API}/recibos/${recibo.folio}/pdf`, (r) => r.fulfill({
      contentType: 'application/pdf', body: `%PDF-1.4\n% ${recibo.folio}\n%%EOF`,
    }))
  }
  await page.goto(EXPEDIENTE)
  const lista = zonaRecibos(page)
  await expect(lista.getByRole('listitem')).toHaveCount(3)
  await expect(lista.getByRole('listitem').first()).toContainText(reciente.folio)
  await expect(lista.getByRole('listitem').first().getByText(/^vigente$/i)).toBeVisible()
  await expect(lista.getByRole('listitem').filter({ hasText: cancelado.folio })).toContainText('cancelado')
  await expect(lista.locator(`time[datetime="${reciente.emitido_en}"]`)).toBeVisible()
  const noDisponible = lista.getByRole('listitem').filter({ hasText: sinPdf.folio })
  await expect(noDisponible.getByText('PDF no disponible')).toBeVisible()
  await expect(noDisponible.getByRole('button')).toHaveCount(0)

  for (const recibo of [reciente, cancelado]) {
    const descarga = page.waitForEvent('download')
    await lista.getByRole('button', { name: `Descargar PDF ${recibo.folio}` }).click()
    const archivo = await descarga
    expect(archivo.suggestedFilename()).toBe(`${recibo.folio}.pdf`)
    expect(await readFile(await archivo.path(), 'utf8')).toBe(`%PDF-1.4\n% ${recibo.folio}\n%%EOF`)
  }
})

test('distingue un error de consulta de una lista vacía y permite reintentar', async ({ page }) => {
  await simularExpediente(page)
  let falla = true
  await page.route(`**${API}/recibos`, (r) => falla
    ? r.fulfill({ status: 503, json: { type: 'no-disponible', status: 503, title: 'No se pudieron consultar los recibos' } })
    : r.fulfill({ json: [] }))
  await page.goto(EXPEDIENTE)
  const lista = zonaRecibos(page)
  await expect(lista.getByRole('alert')).toHaveText('No se pudieron consultar los recibos', { timeout: 15_000 })
  falla = false
  await lista.getByRole('button', { name: 'Reintentar' }).click()
  await expect(lista.getByText('Todavía no hay recibos oficiales para este trámite.')).toBeVisible()
})

test('avisa en la fila si el PDF desaparece después de la consulta', async ({ page }) => {
  await simularExpediente(page)
  await page.route(`**${API}/recibos`, (r) => r.fulfill({ json: [reciente] }))
  await page.route(`**${API}/recibos/${reciente.folio}/pdf`, (r) =>
    r.fulfill({ status: 404, json: { type: 'no-encontrado', status: 404, title: 'No se encontró el PDF' } }))
  await page.goto(EXPEDIENTE)
  const fila = zonaRecibos(page).getByRole('listitem').filter({ hasText: reciente.folio })
  await fila.getByRole('button', { name: `Descargar PDF ${reciente.folio}` }).click()
  await expect(fila.getByRole('alert')).toHaveText('El PDF ya no está disponible.')
})

test('actualiza el listado cuando se emite y ofrece una sola descarga en el expediente', async ({ page }) => {
  await page.clock.install()
  await simularExpediente(page, 'por_autorizar')
  let emitido = false
  await page.route(`**${API}/recibos`, (r) => r.fulfill({ json: emitido ? [reciente] : [] }))
  await page.route(`**${API}/pago`, (r) => r.fulfill({ json: {
    ...pago,
    recibo: emitido ? { folio: reciente.folio, uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0060d', cancelado: false } : null,
  } }))
  await page.goto(EXPEDIENTE)
  await expect(page.getByText('Generando tu recibo oficial…')).toBeVisible()
  await expect(page.getByText('Todavía no hay recibos oficiales para este trámite.')).toBeVisible()
  emitido = true
  await page.clock.runFor(3_000)
  await expect(page.getByRole('button', { name: `Descargar PDF ${reciente.folio}` })).toBeVisible()
  await expect(page.getByRole('link', { name: new RegExp(reciente.folio) })).toHaveCount(0)
})
