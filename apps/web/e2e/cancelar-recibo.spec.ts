import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// RF-PAG-07 · Caja cancela un recibo oficial con justificación. API simulada (page.route), sin base ni Openpay.

const FOLIO = 'REC-2026-0000451'
const caja = { rol: 'CAJ', elevada: true, segundo_factor: true, permisos: ['pago:conciliar:todos', 'recibo:cancelar:todos', 'webhook:leer:todos'] }
const reporte = { discrepancias: [], cargos_abiertos: 0, siguiente: null }
const vigente = {
  folio: FOLIO,
  folio_tramite: 'CAT-2026-000123',
  monto: '969.98',
  emitido_en: '2026-11-13T10:00:00Z',
  estado: 'vigente',
  cancelado_en: null,
  motivo_cancelacion: null,
}
const noExiste = { type: 'no-encontrado', title: 'No encontramos lo que buscas', status: 404 }

/** Simula la API; devuelve los motivos que llegaron al POST de cancelación. */
async function simularApi(page: Page, sesion: object) {
  const motivos: string[] = []
  let actual: Record<string, unknown> = vigente
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: reporte }))
  await page.route('**/api/v1/recibos-oficiales/**', async (r) => {
    const url = new URL(r.request().url())
    if (!url.pathname.includes(FOLIO)) return r.fulfill({ status: 404, contentType: 'application/problem+json', json: noExiste })
    if (r.request().method() === 'POST') {
      const { motivo } = r.request().postDataJSON() as { motivo: string }
      motivos.push(motivo)
      actual = { ...vigente, estado: 'cancelado', cancelado_en: '2026-11-25T16:00:00Z', motivo_cancelacion: motivo }
    }
    return r.fulfill({ json: actual })
  })
  return motivos
}

test('RF-PAG-07 · Caja busca un recibo y lo cancela con justificación sin que brinque nada', async ({ page }) => {
  const motivos = await simularApi(page, caja)
  await page.goto('/personal/conciliacion')
  // Por CSS y no por rol: con el diálogo abierto, lo de atrás sale del árbol de accesibilidad y hay que medirlo igual.
  const panel = page.locator('h2', { hasText: 'Cancelar un recibo oficial' })
  await expect(panel).toBeVisible()
  const campo = page.getByLabel('Folio del recibo')
  const buscar = page.locator('button', { hasText: 'Buscar recibo' })

  // El folio se valida antes de preguntar a la API.
  await campo.fill('REC-1')
  await buscar.click()
  await expect(page.getByText('El folio es como REC-2026-0000451')).toBeVisible()

  const seccion = page.locator('section', { has: panel })
  const cajas = { panel, buscar, estado: seccion.getByText('Estado', { exact: true }), tramite: seccion.getByText('Trámite', { exact: true }) }
  await campo.fill(FOLIO.toLowerCase())
  await sinBrincos(page, cajas, async () => {
    await buscar.click()
    await expect(page.getByText('CAT-2026-000123')).toBeVisible()
  })
  await expect(seccion.getByText('Vigente', { exact: true })).toBeVisible()
  await expect(page.getByText('$969.98')).toBeVisible()

  await page.getByRole('button', { name: 'Cancelar recibo' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo.getByText(`Cancelar el recibo ${FOLIO}`)).toBeVisible()
  // Justificación obligatoria: con menos de 5 caracteres no se manda nada.
  await dialogo.getByLabel('Motivo').fill('no')
  await dialogo.getByRole('button', { name: 'Cancelar recibo', exact: true }).click()
  await expect(dialogo.getByText('Explica el motivo en al menos 5 caracteres')).toBeVisible()
  expect(motivos).toEqual([])

  await sinBrincos(page, cajas, async () => {
    await dialogo.getByLabel('Motivo').fill('Cobro duplicado; se devolvió en Openpay')
    await dialogo.getByRole('button', { name: 'Cancelar recibo', exact: true }).click()
    await expect(page.getByText('Cancelado el', { exact: false })).toBeVisible()
  })
  expect(motivos).toEqual(['Cobro duplicado; se devolvió en Openpay'])
  await expect(seccion.getByText('Cancelado', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cancelar recibo' })).toHaveCount(0)
})

test('RF-PAG-07 · un folio que no existe lo dice sin mover el panel', async ({ page }) => {
  await simularApi(page, caja)
  await page.goto('/personal/conciliacion')
  await page.getByLabel('Folio del recibo').fill('REC-2026-0009999')
  await page.getByRole('button', { name: 'Buscar recibo' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'No existe un recibo con ese folio' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cancelar recibo' })).toHaveCount(0)
})

test('RF-PAG-07 · sin el permiso recibo:cancelar:todos no aparece el panel', async ({ page }) => {
  await simularApi(page, { ...caja, permisos: ['pago:conciliar:todos'] })
  await page.goto('/personal/conciliacion')
  await expect(page.getByRole('heading', { name: 'Conciliación de pagos' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Cancelar un recibo oficial' })).toHaveCount(0)
})
