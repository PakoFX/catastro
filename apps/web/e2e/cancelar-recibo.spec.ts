import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// RF-PAG-07 · el Gestor pide y el Director autoriza cancelar un recibo. API simulada (page.route), sin base ni Openpay.

const FOLIO = 'REC-2026-0000451'
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['pago:conciliar:todos', 'recibo:pedir_cancelacion:todos'] }
const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['pago:conciliar:todos', 'pago:resolver:todos', 'recibo:cancelar:todos'] }
const reporte = { discrepancias: [], cancelaciones: [], cargos_abiertos: 0, siguiente: null }
const vigente = {
  folio: FOLIO,
  folio_tramite: 'CAT-2026-000123',
  monto: '969.98',
  emitido_en: '2026-11-13T10:00:00Z',
  estado: 'vigente',
  cancelado_en: null,
  motivo_cancelacion: null,
  cancelacion_pedida: null as string | null,
}
const noExiste = { type: 'no-encontrado', title: 'No encontramos lo que buscas', status: 404 }

/** Simula la API; devuelve los motivos que llegaron al POST de cancelación. */
async function simularApi(page: Page, sesion: object, inicial: object = vigente) {
  const motivos: string[] = []
  let actual: Record<string, unknown> = { ...inicial }
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: reporte }))
  await page.route('**/api/v1/recibos-oficiales/**', async (r) => {
    const url = new URL(r.request().url())
    if (!url.pathname.includes(FOLIO)) return r.fulfill({ status: 404, contentType: 'application/problem+json', json: noExiste })
    if (r.request().method() === 'POST') {
      const { motivo } = r.request().postDataJSON() as { motivo: string }
      motivos.push(motivo)
      if (url.pathname.endsWith('/solicitud-cancelacion')) actual = { ...actual, cancelacion_pedida: motivo }
      else actual = { ...actual, estado: 'cancelado', cancelado_en: '2026-11-25T16:00:00Z', motivo_cancelacion: motivo }
    }
    return r.fulfill({ json: actual })
  })
  return motivos
}

test('RF-PAG-07 · el Director autoriza la cancelación pedida sin que brinque nada', async ({ page }) => {
  const motivos = await simularApi(page, director, { ...vigente, cancelacion_pedida: 'Cobro duplicado' })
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

  await page.getByRole('button', { name: 'Autorizar cancelación' }).click()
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
  await expect(page.getByRole('button', { name: 'Autorizar cancelación' })).toHaveCount(0)
})

test('RF-PAG-07 · el Gestor pide la cancelación y queda en espera del Director', async ({ page }) => {
  const motivos = await simularApi(page, gestor)
  await page.goto('/personal/conciliacion')
  await page.getByLabel('Folio del recibo').fill(FOLIO)
  await page.getByRole('button', { name: 'Buscar recibo' }).click()
  await page.getByRole('button', { name: 'Pedir cancelación' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('Cobro duplicado')
  await dialogo.getByRole('button', { name: 'Pedir cancelación' }).click()
  await expect(page.getByText('La cancelación espera al Director.')).toBeVisible()
  expect(motivos).toEqual(['Cobro duplicado'])
  await expect(page.getByRole('button', { name: 'Autorizar cancelación' })).toHaveCount(0)
})

test('RF-PAG-07 · un folio que no existe lo dice sin mover el panel', async ({ page }) => {
  await simularApi(page, gestor)
  await page.goto('/personal/conciliacion')
  await page.getByLabel('Folio del recibo').fill('REC-2026-0009999')
  await page.getByRole('button', { name: 'Buscar recibo' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'No existe un recibo con ese folio' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Pedir cancelación' })).toHaveCount(0)
})

test('RF-PAG-07 · sin permisos de recibos no aparece el panel', async ({ page }) => {
  await simularApi(page, { ...gestor, permisos: ['pago:conciliar:todos'] })
  await page.goto('/personal/conciliacion')
  await expect(page.getByRole('heading', { name: 'Conciliación de pagos' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Cancelar un recibo oficial' })).toHaveCount(0)
})

test('#693 · el Director certifica una devolución ya realizada', async ({ page }) => {
  await simularApi(page, director)
  const solicitudes: unknown[] = []
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({
    json: solicitudes.length ? reporte : {
      ...reporte,
      discrepancias: [{
        pago_id: 693, openpay_id: 'cargo-693', folio: 'CAT-2026-000123', metodo: 'bank_account',
        monto: '500.00', monto_orden: '500.00', completado_en: '2026-11-16T21:39:03Z',
        motivo: 'Se rechazó sin hacer el plano: devolver', propuesta: 'La devolución fue realizada',
        requiere_confirmar_devolucion: true,
      }],
    },
  }))
  await page.route('**/api/v1/pagos/693/resolucion', async (r) => {
    solicitudes.push(r.request().postDataJSON())
    await r.fulfill({ status: 204 })
  })
  const confirmar = 'Confirmar devolución realizada'
  await page.goto('/personal/conciliacion')
  await page.getByRole('button', { name: confirmar }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo.getByText(/Confirma que ya se devolvieron \$500\.00/)).toBeVisible()
  expect(solicitudes).toEqual([])
  await dialogo.getByLabel('Motivo').fill('Devolución externa verificada')
  await dialogo.getByRole('button', { name: confirmar, exact: true }).click()
  await expect(page.getByRole('button', { name: confirmar })).toHaveCount(0)
  expect(solicitudes).toEqual([{ acepta: true, nota: 'Devolución externa verificada', confirma_devolucion: true }])
})

test('#694 · las cancelaciones pendientes son botones que llenan y consultan el recibo', async ({ page }) => {
  await simularApi(page, director, { ...vigente, cancelacion_pedida: 'Cobro duplicado' })
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({
    json: { ...reporte, cancelaciones: [FOLIO, 'REC-2026-0000452'] },
  }))
  await page.goto('/personal/conciliacion')
  const boton = page.getByRole('button', { name: FOLIO, exact: true })
  await expect(boton).toBeVisible()
  await expect(page.getByRole('button', { name: 'REC-2026-0000452', exact: true })).toBeVisible()
  await boton.click()
  await expect(page.getByLabel('Folio del recibo')).toHaveValue(FOLIO)
  await expect(page.getByText('CAT-2026-000123')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Autorizar cancelación' })).toBeVisible()
})

test('#694 · Conciliar ahora usa singular correcto y muestra el error 503 de Openpay', async ({ page }) => {
  await simularApi(page, director)
  let intentos = 0
  await page.route('**/api/v1/pagos/conciliacion', (r) => {
    if (r.request().method() === 'POST') {
      intentos += 1
      if (intentos === 1) return r.fulfill({ json: { ordenes_expiradas: 1, cargos_por_consultar: 1 } })
      return r.fulfill({
        status: 503,
        contentType: 'application/problem+json',
        json: {
          type: 'no-disponible',
          title: 'No se pudo completar la conciliación con Openpay; la conciliación automática de las 03:00 lo reintentará. Si el problema persiste, revisa la configuración de la pasarela.',
          status: 503,
        },
      })
    }
    return r.fulfill({ json: reporte })
  })
  await page.goto('/personal/conciliacion')
  const boton = page.getByRole('button', { name: 'Conciliar ahora' })
  await boton.click()
  await expect(page.getByText('1 cargo por re-consultar en Openpay; 1 orden vencida expirada')).toBeVisible()
  await boton.click()
  await expect(page.getByText(/conciliación automática de las 03:00 lo reintentará/)).toBeVisible()
})
