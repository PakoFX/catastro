import AxeBuilder from '@axe-core/playwright'
import { desgloseDerechos } from './desglose-pago'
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
const pagoPendiente = (monto: string) => ({ exento: false, ...desgloseDerechos(monto), conceptos: [{ descripcion: 'Tarifa', monto }], orden: null, cargos: [], recibo: null })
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
  await expect(page.getByRole('link', { name: 'Descargar recibo oficial (PDF) · cancelado' })).toHaveAttribute('download', 'REC-2026-0000451.pdf')
})

test('#693 · el expediente rechazado conserva sus pagos y el estado de cada devolución', async ({ page }) => {
  const folio = 'CAT-2026-000405'
  await simularApi(page, folio, 'alta', 'rechazado', {
    status: 200,
    json: {
      ...pagoPendiente('0.00'),
      historial: [
        { monto: '500.00', metodo: 'bank_account', estado: 'completed', completado_en: '2026-11-16T21:39:03Z', devolucion: 'en_proceso' },
        { monto: '200.00', metodo: 'store', estado: 'refunded', completado_en: '2026-11-15T21:39:03Z', devolucion: 'hecha' },
        { monto: '100.00', metodo: 'store', estado: 'completed', completado_en: '2026-11-14T21:39:03Z', devolucion: 'sin_confirmacion' },
      ],
    },
  })
  await page.goto(`/mis-tramites/${folio}`)
  await expect(page.getByText('Pagado $500.00 · Devolución en proceso')).toBeVisible()
  await expect(page.getByText('Pagado $200.00 · Devolución hecha')).toBeVisible()
  await expect(page.getByText('Pagado $100.00 · Sin confirmación de devolución')).toBeVisible()
  await expect(page.getByRole('link', { name: /Pagar/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Pagar/ })).toHaveCount(0)
})

test('#490 · la diferencia de un alta le explica al ciudadano por qué se le cobra', async ({ page }) => {
  const folio = 'CAT-2026-000404'
  const explicacion = 'Catastro midió tu terreno y tiene 1,208.33 m²; tu escritura dice 123 m². El plano catastral incluye hasta 1,000 m² '
    + 'y cada 100 m² de más se cobran aparte: por eso se cobran 3 bloques más, que no estaban en tu primer pago. '
    + 'Cuando lo pagues, la Dirección de Catastro podrá autorizar tu alta.'
  const diferencia = {
    exento: false, ...desgloseDerechos('150.00'), conceptos: [{ descripcion: 'Plano: cada 100 m² adicionales × 3', monto: '150.00' }],
    orden: { estado: 'pendiente', fecha_limite: '2026-12-13T12:00:00Z' }, cargos: [], recibo: null, explicacion,
  }
  await simularApi(page, folio, 'alta', 'por_autorizar', { status: 200, json: diferencia })
  // La diferencia se cobra después del primer pago: el alta ya pasó por «pagado» (sin eso no se puede pagar).
  await page.route(`**/api/v1/tramites/${folio}`, (r) => r.fulfill({ json: { ...detalle(folio, 'alta', 'por_autorizar'), eventos: [
    { de: 'por_pagar', a: 'pagado', motivo: null, creado_en: '2026-11-14T10:00:00Z' },
    { de: 'pagado', a: 'por_autorizar', motivo: null, creado_en: '2026-11-20T10:00:00Z' },
  ] } }))
  // El alta se cobra: aquí sí tiene tarifa vigente (la ruta registrada al final es la que responde).
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: {
    elementos: [...tarifas.elementos, { tipo_tramite: 'alta', concepto: 'Plano catastral', monto: '500.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }],
    total: 3,
  } }))
  await page.goto(`/mis-tramites/${folio}`)
  const porQue = page.getByRole('region', { name: 'Por qué se te cobra' })
  await expect(porQue).toContainText(explicacion)
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])

  await page.getByRole('link', { name: /Pagar \$150\.00/ }).click()
  // Primero la página de pago: si no, la aserción encuentra el recuadro del expediente antes de navegar.
  await expect(page.getByRole('heading', { name: 'Pago de tu trámite' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Por qué se te cobra' })).toContainText('se cobran 3 bloques más')
})
