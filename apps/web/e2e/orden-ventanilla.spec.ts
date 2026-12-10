import { expect, test } from '@playwright/test'

import { desgloseDerechos } from './desglose-pago'
import { sinBrincos } from './sinBrincos'

const folio = 'CAT-2026-000945'
const ruta = `**/api/v1/tramites/${folio}`

for (const metodo of ['bank_account', 'store'] as const) {
  test(`RF-PAG-10 · genera y descarga la orden de ${metodo} desde la bandeja`, async ({ page }) => {
    let generada = false
    const vencimiento = new Date(Date.now() + 72 * 60 * 60 * 1000).toISOString()
    const cargo = {
      openpay_id: 'trficticio',
      metodo,
      estado: 'in_progress',
      monto: '200.00',
      referencia: metodo === 'store' ? '0135442522910660' : '646180157400000001',
    }
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
      json: {
        rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false,
        permisos: ['tramite:ver:todos', 'pago:referencia:todos'],
      },
    }))
    await page.route(ruta, (r) => r.fulfill({
      json: {
        folio, tipo: 'cedula', estado: 'por_pagar', titular: 'Solicitante Ficticio',
        fecha_solicitud: '2026-12-09T09:00:00Z', fecha_limite: '2026-12-31',
        eventos: [], requisitos: [], sin_cuenta: true, mio: generada,
      },
    }))
    await page.route(`${ruta}/caso`, (r) => r.fulfill({
      json: { mio: generada, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] },
    }))
    await page.route(`${ruta}/pago`, (r) => r.fulfill({
      json: {
        exento: false, ...desgloseDerechos('200.00'), conceptos: [],
        orden: generada ? { estado: 'pendiente', fecha_limite: vencimiento } : null,
        cargos: generada ? [{ ...cargo, creado_en: new Date().toISOString() }] : [],
        recibo: null,
      },
    }))
    await page.route(`${ruta}/referencias-pago`, (r) => {
      expect(r.request().postDataJSON()).toEqual({ metodo, correo: 'solicitante@example.com' })
      expect(r.request().headers()['idempotency-key']).toBeTruthy()
      generada = true
      return r.fulfill({ status: 201, json: cargo })
    })
    await page.route(`${ruta}/orden-pago`, (r) => r.fulfill({
      contentType: 'application/pdf',
      body: '%PDF-1.7',
    }))

    await page.goto(`/personal/bandeja/${folio}`)
    const enviar = page.getByRole('button', { name: 'Generar referencia' })
    const correo = page.getByLabel('Correo de contacto')
    const plazo = page.getByRole('status').filter({ hasText: 'Pagar antes de' })
    await expect(enviar).toBeEnabled()
    await expect(page.getByRole('button', { name: 'Descargar orden de pago' })).toBeDisabled()
    await page.getByRole('radio', { name: metodo === 'store' ? 'Efectivo en tienda' : 'Transferencia SPEI' }).check()
    await correo.fill('solicitante@example.com')
    const pdf = page.getByRole('link', { name: 'Descargar orden de pago' })
    await sinBrincos(page, { correo, plazo }, async () => {
      await enviar.click()
      await expect(pdf).toBeVisible()
    })
    const descarga = page.waitForEvent('download')
    await pdf.click()
    expect((await descarga).suggestedFilename()).toBe('OP-2026-000945.pdf')

    await page.reload()
    await expect(pdf).toBeVisible()
  })
}
