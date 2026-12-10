import { expect, test, type Page } from '@playwright/test'

// El recuadro «Pago» del expediente solo aparece en los trámites que se cobran: los que tienen tarifa vigente
// según GET /tarifas/vigentes. Este fixture publica cédula y constancia, sin tarifa para el alta.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] }
const tarifas = {
  elementos: [
    { tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
    { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '200.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
  ],
  total: 2,
}
const detalle = (folio: string, tipo: string, estado: string) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  eventos: [{ de: 'recibido', a: estado, motivo: null, creado_en: '2026-11-13T10:00:00Z' }],
  requisitos: [],
})
const pagoPendiente = (monto: string) => ({ exento: false, monto, conceptos: [{ descripcion: 'Tarifa', monto }], orden: null, cargos: [], recibo: null })
const sinTarifa = { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', status: 409, detail: 'No hay tarifa vigente para este trámite' }

/** Simula la API; devuelve cuántas veces se pidió el pago del trámite. */
async function simularApi(page: Page, folio: string, tipo: string, estado: string, pago: { status: number; json: object }) {
  const pedidos = { pago: 0 }
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifas }))
  await page.route(`**/api/v1/tramites/${folio}`, (r) => r.fulfill({ json: detalle(folio, tipo, estado) }))
  await page.route(`**/api/v1/tramites/${folio}/caso`, (r) =>
    r.fulfill({ json: { mio: false, falta_aceptar: false, visitas: [], tipos_documento: [] } }),
  )
  await page.route(`**/api/v1/tramites/${folio}/pago`, (r) => {
    pedidos.pago++
    return r.fulfill({ status: pago.status, contentType: pago.status >= 400 ? 'application/problem+json' : 'application/json', json: pago.json })
  })
  await page.route(`**/api/v1/tramites/${folio}/recibos`, (r) => r.fulfill({ json: [] }))
  return pedidos
}

test('el alta no muestra el recuadro de pago ni «No hay tarifa vigente»', async ({ page }) => {
  const pedidos = await simularApi(page, 'CAT-2026-000400', 'alta', 'por_autorizar', { status: 409, json: sinTarifa })
  await page.goto('/mis-tramites/CAT-2026-000400')
  await expect(page.getByRole('heading', { name: 'Historial' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Pago', exact: true })).toHaveCount(0)
  await expect(page.getByText('No hay tarifa vigente')).toHaveCount(0)
  expect(pedidos.pago).toBe(0) // ni siquiera se pregunta por el pago
})

for (const [tipo, monto] of [
  ['cedula', '969.98'],
  ['no_adeudo', '200.00'],
] as const) {
  test(`${tipo} «por pagar» sí muestra el recuadro con su monto`, async ({ page }) => {
    const folio = tipo === 'cedula' ? 'CAT-2026-000401' : 'CAT-2026-000402'
    await simularApi(page, folio, tipo, 'por_pagar', { status: 200, json: pagoPendiente(monto) })
    await page.goto(`/mis-tramites/${folio}`)
    await expect(page.getByRole('heading', { name: 'Pago', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: new RegExp(`Pagar \\$${monto.replace('.', '\\.')}`) })).toBeVisible()
  })
}

test('si se canceló el recibo oficial, el ciudadano lo ve en el botón del recibo', async ({ page }) => {
  const folio = 'CAT-2026-000403'
  const pagado = {
    ...pagoPendiente('969.98'),
    orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
    recibo: { folio: 'REC-2026-0000451', uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d', cancelado: true },
  }
  await simularApi(page, folio, 'cedula', 'por_autorizar', { status: 200, json: pagado })
  await page.goto(`/mis-tramites/${folio}`)
  await expect(page.getByRole('link', { name: /Recibo oficial REC-2026-0000451 · cancelado/ })).toBeVisible()
})
