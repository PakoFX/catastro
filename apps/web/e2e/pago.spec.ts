import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const FOLIO = 'CAT-2026-000005'
const RUTA = `/mis-tramites/${FOLIO}/pago`

const sesion = {
  rol: 'CIU',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['pago:pagar:propios', 'tramite:solicitar:propios'],
}
const detalle = {
  folio: FOLIO,
  tipo: 'cedula',
  estado: 'por_pagar',
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  eventos: [],
  requisitos: [],
}
const sinCargo = {
  exento: false,
  monto: '969.98',
  conceptos: [{ descripcion: 'Cédula catastral', monto: '969.98' }],
  orden: null,
  cargos: [],
  recibo: null,
}
const cargo = {
  openpay_id: 'trprueba0000000000001',
  metodo: 'bank_account',
  estado: 'in_progress',
  monto: '969.98',
  referencia: '000000000000000001',
  url_comprobante: null,
  creado_en: '2026-11-13T21:39:03Z',
}
const conCargo = { ...sinCargo, orden: { estado: 'pendiente', fecha_limite: '2026-11-16T21:39:03Z' }, cargos: [cargo] }

/** API simulado. `esperar` retiene las respuestas del trámite y del pago hasta que se suelte. */
async function simularApi(
  page: Page,
  { esperar, pagoInicial = sinCargo, tipo = 'cedula' }: { esperar?: Promise<void>; pagoInicial?: object; tipo?: 'cedula' | 'predial' } = {},
) {
  let pago = pagoInicial
  await page.route('https://js.openpay.mx/**', (r) => r.abort())
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, async (r) => {
    await esperar
    await r.fulfill({ json: { ...detalle, tipo } })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, async (r) => {
    await esperar
    await r.fulfill({ json: pago })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, async (r) => {
    pago = conCargo
    await r.fulfill({ status: 201, json: { ...cargo, url_3ds: null } })
  })
}

const opcion = (page: Page, nombre: RegExp) => page.locator('div.rounded-md.border').filter({ has: page.getByRole('radio', { name: nombre }) })

test('RF-PAG-09 · muestra el desglose guardado y el saldo de cada bimestre', async ({ page }) => {
  await simularApi(page, {
    tipo: 'predial',
    pagoInicial: {
      ...sinCargo,
      orden: conCargo.orden,
      monto: '188.00',
      conceptos: [
        {
          descripcion: 'Predial 2026, bimestre 2',
          monto: '82.50',
          desglose_predial: { importe_base: '100.00', recargos: '5.50', descuentos: '3.00', abonos_anteriores: '20.00' },
        },
        { descripcion: 'Predial 2026, bimestre 3', monto: '105.50' },
      ],
    },
  })
  await page.goto(RUTA)
  const orden = page.getByRole('complementary')
  for (const texto of [
    'Importe base', '$100.00', 'Recargos', '$5.50', 'Descuentos', '$3.00',
    'Abonos anteriores', '$20.00', '$82.50', '$105.50', '$188.00',
  ]) {
    await expect(orden.getByText(texto, { exact: true })).toBeVisible()
  }
  await expect(orden.getByText('Importe base')).toHaveCount(1)
})

test('RF-PAG-01 · la página no brinca al cargar', async ({ page }) => {
  let soltar = () => {}
  const esperar = new Promise<void>((r) => (soltar = r))
  await simularApi(page, { esperar })
  await page.goto(RUTA)
  const titulo = page.getByRole('heading', { level: 1 })
  await expect(titulo).toBeVisible()
  await sinBrincos(page, { titulo, pasos: page.getByRole('list', { name: 'Avance del trámite' }) }, async () => {
    soltar()
    await expect(page.getByText('Cédula catastral · CAT-2026-000005')).toBeVisible()
  })
})

test('RF-PAG-01 · cambiar de método no mueve nada', async ({ page }) => {
  await simularApi(page)
  await page.goto(RUTA)
  const spei = opcion(page, /Transferencia SPEI/)
  await expect(spei).toBeVisible()
  const elementos = {
    tarjeta: opcion(page, /Tarjeta de crédito/),
    spei,
    tienda: opcion(page, /Efectivo en tienda/),
    orden: page.getByRole('complementary'),
    pagar: page.getByRole('button', { name: /Pagar \$969\.98/ }),
  }
  await sinBrincos(page, elementos, () => page.getByRole('radio', { name: /Transferencia SPEI/ }).check())
  await sinBrincos(page, elementos, () => page.getByRole('radio', { name: /Efectivo en tienda/ }).check())
  await sinBrincos(page, elementos, () => page.getByRole('radio', { name: /Tarjeta de crédito/ }).check())
})

test('RF-PAG-02 · los errores de la tarjeta no empujan nada', async ({ page }) => {
  await simularApi(page)
  await page.goto(RUTA)
  await expect(opcion(page, /Transferencia SPEI/)).toBeVisible()
  await sinBrincos(
    page,
    { spei: opcion(page, /Transferencia SPEI/), numero: page.getByLabel('Número de tarjeta'), cvv: page.getByLabel('CVV') },
    async () => {
      await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
      await expect(page.getByText('Número de tarjeta incompleto')).toBeVisible()
    },
  )
})

test('RF-PAG-03 · generar el cargo SPEI no mueve lo que ya estaba', async ({ page }) => {
  await simularApi(page)
  await page.goto(RUTA)
  await page.getByRole('radio', { name: /Transferencia SPEI/ }).check()
  await sinBrincos(
    page,
    {
      titulo: page.getByRole('heading', { name: '¿Cómo quieres pagar?' }),
      spei: opcion(page, /Transferencia SPEI/),
      tienda: opcion(page, /Efectivo en tienda/),
      orden: page.getByRole('heading', { name: 'Orden de pago' }),
      total: page.getByRole('complementary').getByText('Total'),
    },
    async () => {
      await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
      await expect(page.getByText('000000000000000001')).toBeVisible()
    },
  )
  // RF-PAG-01: con la orden pendiente se puede imprimir.
  await expect(page.getByRole('link', { name: /Orden de pago/ })).toHaveAttribute('href', '/api/v1/tramites/CAT-2026-000005/orden-pago')
})
