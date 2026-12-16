import { expect, test, type Page } from '@playwright/test'
import { desgloseDerechos } from './desglose-pago'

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
  eventos: [] as { a: string; creado_en: string }[],
  requisitos: [],
}
const sinCargo = {
  exento: false,
  ...desgloseDerechos('969.98'),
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
  { esperar, pagoInicial = sinCargo, tipo = 'cedula', estado = detalle.estado, eventos = detalle.eventos, visitas = [] }: {
    esperar?: Promise<void>; pagoInicial?: object; tipo?: string; estado?: string; eventos?: { a: string; creado_en: string }[]
    visitas?: { id: number; programada: string; procede?: boolean }[]
  } = {},
) {
  let pago = pagoInicial
  await page.route('https://js.openpay.mx/**', (r) => r.abort())
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, async (r) => {
    await esperar
    await r.fulfill({ json: { ...detalle, tipo, estado, eventos } })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { mio: false, falta_aceptar: false, visitas, tipos_documento: [] } }),
  )
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({
    json: { elementos: [{ tipo_tramite: tipo, concepto: 'Derechos catastrales', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }], total: 1 },
  }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, async (r) => {
    await esperar
    await r.fulfill({ json: pago })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, async (r) => {
    pago = conCargo
    await r.fulfill({ status: 201, json: { ...cargo, url_3ds: null } })
  })
}

const opcion = (page: Page, nombre: RegExp) => page.locator('div.rounded-md.border').filter({ has: page.getByRole('radio', { name: nombre }) })

async function ingresarTarjeta(page: Page) {
  await page.clock.setFixedTime(new Date('2026-12-09T12:00:00Z'))
  await page.route('https://js.openpay.mx/**', (r) => r.fulfill({
    contentType: 'application/javascript',
    body: `window.OpenPay = {
      setId() {}, setApiKey() {}, setSandboxMode() {},
      deviceData: { setup() { return 'sesion-demo' } },
      token: { create(_datos, listo) { listo({ data: { id: 'token-demo' } }) } }
    }`,
  }))
  await page.goto(RUTA)
  await page.getByLabel('Número de tarjeta').fill('4111111111111111')
  await page.getByLabel('Nombre como aparece en la tarjeta').fill('Usuario Demo')
  await page.getByLabel('Vencimiento').fill('1226')
  await page.getByLabel('CVV').fill('123')
}

test('#1038 · muestra fondos insuficientes en la alerta del formulario', async ({ page }) => {
  await simularApi(page)
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => r.fulfill({
    status: 422,
    contentType: 'application/problem+json',
    json: { type: 'validacion-fallida', title: 'Hay datos por corregir', status: 422,
      campos: { tarjeta: 'La tarjeta no tiene fondos suficientes.' } },
  }))
  await ingresarTarjeta(page)
  await sinBrincos(page, {
    numero: page.getByLabel('Número de tarjeta'),
    pagar: page.getByRole('button', { name: /Pagar \$969\.98/ }),
  }, async () => {
    await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
    await expect(page.getByRole('alert').filter({ hasText: 'La tarjeta no tiene fondos suficientes.' })).toBeVisible()
  })
})

for (const caso of ['red', 'html', '503'] as const) {
  test(`#1038 · ofrece consultar sin volver a cobrar ante ${caso}`, async ({ page }) => {
    let envios = 0
    await simularApi(page)
    await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => {
      envios++
      if (caso === 'red') return r.abort('connectionreset')
      if (caso === 'html') return r.fulfill({ status: 502, contentType: 'text/html', body: '<html>Bad Gateway</html>' })
      return r.fulfill({
        status: 503,
        contentType: 'application/problem+json',
        json: { type: 'resultado-pago-desconocido', title: 'El servicio de pagos no está disponible', status: 503 },
      })
    })
    await page.route(`**/api/v1/tramites/${FOLIO}/pagos/verificar-intento`, (r) =>
      r.fulfill({ json: { ...sinCargo, verificacion_pendiente: true } }),
    )
    await ingresarTarjeta(page)
    await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
    const mensaje = { red: 'Se perdió la conexión', html: 'respuesta inesperada', '503': 'no está disponible' }[caso]
    await expect(page.getByRole('alert').filter({ hasText: mensaje })).toBeVisible()
    await page.getByRole('button', { name: 'Verificar intento' }).click()
    await expect(page.getByText('El intento queda en revisión.', { exact: false })).toBeVisible()
    await expect(page.getByRole('button', { name: /Pagar \$969\.98/ })).toHaveCount(0)
    expect(envios).toBe(1)
  })
}

test('#1038 · el retorno de 3D Secure usa el estado que confirma Openpay', async ({ page }) => {
  const tarjeta = { ...cargo, metodo: 'card', estado: 'charge_pending', referencia: null }
  const urlAutenticacion = 'https://sandbox-api.openpay.mx/v1/comercio/charges/trprueba/redirect'
  await simularApi(page, { pagoInicial: { ...conCargo, cargos: [tarjeta] } })
  let verificaciones = 0
  await page.route((url) => url.pathname.endsWith(`/pagos/${tarjeta.openpay_id}/verificar`), (r) => {
    verificaciones++
    expect(new URL(r.request().url()).searchParams.get('retorno_3ds')).toBe(verificaciones === 1 ? 'true' : null)
    return r.fulfill({ json: { ...conCargo, url_3ds: verificaciones === 1 ? urlAutenticacion : undefined, cargos: [verificaciones === 1 ? tarjeta : {
      ...tarjeta, estado: 'failed', motivo_rechazo: 'La autenticación 3D Secure no se completó.',
    }] } })
  })
  await page.goto(`${RUTA}?id=${tarjeta.openpay_id}`)
  await expect(page.getByRole('status').filter({ hasText: 'La autenticación 3D Secure sigue pendiente.' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Continuar autenticación' })).toHaveAttribute('href', urlAutenticacion)
  await expect(page.getByRole('heading', { name: 'Pago confirmado' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Ya pagué: verificar' }).click()
  await expect(page.getByText('La autenticación 3D Secure no se completó.')).toBeVisible()
  await expect(page.getByRole('heading', { name: '¿Cómo quieres pagar?' })).toBeVisible()
})

for (const metodo of ['bank_account', 'store'] as const) {
  test(`#1038 · el retorno ignora ${metodo} y la confirmación de prueba sigue siendo explícita`, async ({ page }) => {
    const referencia = { ...cargo, metodo }
    await simularApi(page, { pagoInicial: { ...conCargo, cargos: [referencia] } })
    let verificaciones = 0
    await page.route((url) => url.pathname.endsWith(`/pagos/${referencia.openpay_id}/verificar`), (r) => {
      verificaciones++
      expect(new URL(r.request().url()).searchParams.has('retorno_3ds')).toBe(false)
      return r.fulfill({ json: { ...conCargo, orden: { ...conCargo.orden, estado: 'pagada' },
        cargos: [{ ...referencia, estado: 'completed' }] } })
    })
    await page.goto(`${RUTA}?id=${referencia.openpay_id}`)
    await expect(page.getByRole('heading', { name: 'Pago en curso' })).toBeVisible()
    expect(verificaciones).toBe(0)
    await page.getByRole('button', { name: 'Ya pagué', exact: true }).click()
    await expect(page.getByText('Pago registrado en el entorno de pruebas')).toBeVisible()
    await expect(page.getByText('Pago confirmado por Openpay')).toHaveCount(0)
    expect(verificaciones).toBe(1)
  })
}

test('#1038 · el cargo confirmado con orden vencida se muestra en revisión', async ({ page }) => {
  const vencido = { ...sinCargo, orden: { ...conCargo.orden, estado: 'expirada' }, verificacion_pendiente: true }
  await simularApi(page, { pagoInicial: vencido })
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos/verificar-intento`, (r) => r.fulfill({
    json: { ...vencido, cargos: [{ ...cargo, metodo: 'card', estado: 'completed', referencia: null }] },
  }))
  await page.goto(RUTA)
  await page.getByRole('button', { name: 'Verificar intento' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'Openpay confirmó el cargo, pero la orden venció.' })).toBeVisible()
  await expect(page.getByRole('button', { name: /Pagar \$969\.98/ })).toHaveCount(0)
})

test('RF-PAG-09 · muestra el desglose guardado y el saldo de cada bimestre', async ({ page }) => {
  await simularApi(page, {
    tipo: 'predial',
    pagoInicial: {
      ...sinCargo,
      orden: conCargo.orden,
      monto: '188.00',
      subtotal: '188.00',
      impuestos: [{ nombre: 'IVA', monto: null, motivo: 'impuesto predial' }],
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
    'Abonos anteriores', '$20.00', '$82.50', '$105.50', 'No aplica (impuesto predial)',
  ]) {
    await expect(orden.getByText(texto, { exact: true })).toBeVisible()
  }
  await expect(orden.getByText('Importe base')).toHaveCount(1)
  await expect(orden.getByText('$188.00', { exact: true })).toHaveCount(2)
})

test('RF-PAG-01 · muestra subtotal, IVA no aplicable y total de los derechos', async ({ page }) => {
  await simularApi(page)
  await page.goto(RUTA)
  const orden = page.getByRole('complementary')
  await expect(orden).toContainText(/Subtotal.*\$969\.98.*Impuestos.*IVA.*No aplica \(derecho municipal\).*Total.*\$969\.98/s)
})

test('RF-PAG-01 · presenta el impuesto y el total que entrega la API', async ({ page }) => {
  await simularApi(page, {
    pagoInicial: {
      ...sinCargo,
      conceptos: [{ descripcion: 'Concepto de prueba', monto: '100.00' }],
      subtotal: '100.00',
      impuestos: [{ nombre: 'IVA', monto: '16.00', motivo: null }],
      monto: '116.00',
    },
  })
  await page.goto(RUTA)
  await expect(page.getByRole('complementary')).toContainText(/Subtotal.*\$100\.00.*Impuestos.*IVA.*\$16\.00.*Total.*\$116\.00/s)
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

const reciboConfirmado = { folio: 'REC-2026-0000005', uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0060d', cancelado: false }
const confirmacion = { metodo: 'bank_account', monto: '969.98', completado_en: '2026-11-16T21:39:03Z', recibo: reciboConfirmado }
const pagoConfirmado = { ...conCargo, orden: { ...conCargo.orden, estado: 'pagada' }, confirmacion }

for (const caso of [
  // Cada tipo con sus propios pasos (lib/pasos-tramite.ts) y el que le toca según su estado.
  { tipo: 'alta', estado: 'por_autorizar', mensaje: 'El plano está en revisión para autorización de Dirección.',
    etiquetas: ['Expediente', 'Revisión y cobros', 'Pago', 'Visita y trazo', 'Autorización del plano'], actual: 4 },
  { tipo: 'cedula', estado: 'pagado', mensaje: /El Gestor prepara tu cédula/,
    etiquetas: ['Expediente', 'Revisión', 'Pago', 'Captura', 'Firma'], actual: 3 },
  { tipo: 'no_adeudo', estado: 'por_autorizar', mensaje: /Tu constancia está pendiente de firma/,
    etiquetas: ['Solicitud y aceptación', 'Revisión', 'Pago', 'Emisión'], actual: 3 },
] as const) {
  test(`#1050 · confirma el pago de ${caso.tipo} en la página y el expediente`, async ({ page }) => {
    await simularApi(page, {
      tipo: caso.tipo,
      estado: caso.estado,
      eventos: [{ a: 'pagado', creado_en: '2026-12-09T12:00:00Z' }],
      pagoInicial: pagoConfirmado,
    })
    for (const ruta of [RUTA, `/mis-tramites/${FOLIO}`]) {
      await page.goto(ruta)
      const aviso = page.locator('[data-slot="pago-confirmado"]')
      await expect(aviso).toContainText('Transferencia SPEI')
      await expect(aviso).toContainText('16 nov 2026')
      await expect(aviso).toContainText(reciboConfirmado.folio)
      if (ruta === RUTA) {
        await expect(page.getByText(caso.mensaje)).toBeVisible()
        await expect(page.getByRole('link', { name: 'Ver avance del trámite' })).toHaveAttribute('href', `/mis-tramites/${FOLIO}`)
        const pasos = page.getByRole('list', { name: 'Avance del trámite' })
        await expect(pasos.getByRole('listitem')).toContainText([...caso.etiquetas])
        await expect(pasos.locator('[aria-current="step"]')).toContainText(caso.etiquetas[caso.actual]!)
        // #1045: los pasos anteriores dicen que están completados y el actual, que es el actual (no solo el color).
        await expect(pasos.getByRole('listitem').first()).toContainText('(completado)')
        await expect(pasos.getByRole('listitem').filter({ hasText: 'Pago' })).toContainText('(completado)')
        await expect(pasos.locator('[aria-current="step"]')).toContainText(`Paso ${caso.actual + 1}: `)
        await expect(pasos.locator('[aria-current="step"]')).toContainText('(paso actual)')
      }
      const descarga = page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' })
      await expect(descarga).toHaveAttribute('href', `/api/v1/tramites/${FOLIO}/recibos/${reciboConfirmado.folio}/pdf`)
      await expect(descarga).toHaveAttribute('download', `${reciboConfirmado.folio}.pdf`)
    }
  })
}

for (const [tipo, nombre] of [['cedula', 'cédula'], ['no_adeudo', 'constancia']] as const) {
  test(`#1050 · dirige a la ${nombre} ya emitida`, async ({ page }) => {
    await simularApi(page, { tipo, estado: 'emitido', pagoInicial: pagoConfirmado })
    await page.route(`**/api/v1/tramites/${FOLIO}/documento-emitido`, (r) =>
      r.fulfill({ json: { estado: 'vigente', folio: 'DOC-0001', uuid: reciboConfirmado.uuid } }),
    )
    await page.goto(RUTA)
    await page.getByRole('link', { name: `Ver mi ${nombre}` }).click()
    await expect(page).toHaveURL(`/mis-tramites/${FOLIO}#documento-emitido`)
    await expect(page.locator('#documento-emitido').getByRole('link', { name: new RegExp(`Descargar ${nombre}`) })).toBeInViewport()
  })
}

test('#1050 · informa cuándo se programará la visita', async ({ page }) => {
  await simularApi(page, { tipo: 'fusion', estado: 'pagado', pagoInicial: pagoConfirmado })
  await page.goto(RUTA)
  await expect(page.getByText(/Un Gestor programará la visita a tu terreno/)).toBeVisible()
})

test('#1050 · después de una visita procedente el Gestor continúa con el trazo', async ({ page }) => {
  await simularApi(page, {
    tipo: 'alta', estado: 'pagado', pagoInicial: pagoConfirmado,
    visitas: [
      { id: 2, programada: '2026-12-11T15:00:00Z', procede: true },
      { id: 1, programada: '2026-12-10T15:00:00Z', procede: false },
    ],
  })
  await page.goto(RUTA)
  await expect(page.getByText('El Gestor continúa con el trazo para enviarlo a autorización.')).toBeVisible()
})

test('#1060 · muestra el precio por lote, el total y la fecha de pago de una subdivisión', async ({ page }) => {
  await simularApi(page, {
    tipo: 'subdivision', estado: 'pagado', visitas: [{ id: 1, programada: '2026-12-10T15:00:00Z' }],
    pagoInicial: {
      ...pagoConfirmado, ...desgloseDerechos('500.00'),
      conceptos: [{ descripcion: 'Subdivisión (por lote) × 2', monto: '500.00', precio_por_lote: '250.00' }],
      confirmacion: { ...confirmacion, metodo: 'store', monto: '500.00' },
    },
  })
  await page.goto(RUTA)
  const orden = page.getByRole('complementary').filter({ hasText: 'Orden de pago' })
  await expect(orden).toContainText('$250.00 por lote')
  await expect(orden).toContainText('$500.00')
  await expect(orden).toContainText('Pagado el')
  await expect(orden).toContainText('16 nov 2026')
  await expect(orden).not.toContainText('Pagar antes de')
  await expect(page.locator('[data-slot="pago-confirmado"]')).toContainText('Efectivo en tienda')
  await expect(page.getByText(/Tu visita está programada para el 10 dic 2026/)).toBeVisible()
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos/${reciboConfirmado.folio}/pdf`, (r) =>
    r.fulfill({ contentType: 'application/pdf', body: '%PDF-1.7' }),
  )
  const descarga = page.waitForEvent('download')
  await page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' }).click()
  expect((await descarga).suggestedFilename()).toBe(`${reciboConfirmado.folio}.pdf`)
  await page.getByRole('link', { name: 'Ver detalles de la visita' }).click()
  await expect(page.locator('#datos-del-tramite')).toBeInViewport()
})

test('#1050 · el cambio de propietario explica el periodo de oposición', async ({ page }) => {
  await simularApi(page, { tipo: 'cambio_propietario', estado: 'pagado', pagoInicial: pagoConfirmado })
  await page.goto(RUTA)
  await expect(page.getByText(/periodo de oposición de 15 días hábiles/)).toBeVisible()
})

test('KAT-25: el alta pagada muestra la visita y el trazo como paso actual', async ({ page }) => {
  await simularApi(page, { tipo: 'alta', estado: 'pagado' })
  await page.goto(RUTA)
  const pasos = page.getByRole('list', { name: 'Avance del trámite' })
  await expect(pasos.locator('[aria-current="step"]')).toContainText('Visita y trazo')
  await expect(pasos.getByRole('listitem').nth(4)).toContainText('(pendiente)')
})

test('KAT-25: autorizar los cobros del alta precede al pago', async ({ page }) => {
  await simularApi(page, { tipo: 'alta', estado: 'por_autorizar' })
  await page.goto(RUTA)
  const pasos = page.getByRole('list', { name: 'Avance del trámite' })
  await expect(pasos.locator('[aria-current="step"]')).toContainText('Revisión y cobros')
  await expect(page.getByRole('radio', { name: /Tarjeta de cr.dito/ })).toHaveCount(0)
})

test('JES-9 · valida y formatea el vencimiento antes de tokenizar', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-09T12:00:00Z'))
  await simularApi(page)
  let cargaSdk = 0
  await page.route('https://js.openpay.mx/**', (r) => {
    cargaSdk++
    return r.fulfill({ contentType: 'application/javascript', body: `
      window.OpenPay = {
        setId() {}, setApiKey() {}, setSandboxMode() {},
        deviceData: { setup() { return 'sesion-demo' } },
        token: { create(datos, listo) {
          document.body.dataset.numeroPrueba = datos.card_number
          document.body.dataset.vencimientoPrueba = datos.expiration_month + '/' + datos.expiration_year
          listo({ data: { id: 'token-demo' } })
        } }
      }
    ` })
  })
  await page.goto(RUTA)
  const numero = page.getByLabel('Número de tarjeta')
  await numero.fill('4111111111111111')
  await expect(numero).toHaveValue('4111 1111 1111 1111')
  await page.getByLabel('Nombre como aparece en la tarjeta').fill('Usuario Demo')
  await page.getByLabel('CVV').fill('123')
  const vencimiento = page.getByLabel('Vencimiento')
  const pagar = page.getByRole('button', { name: /Pagar \$969\.98/ })
  for (const invalido of ['12/2', '13/27']) {
    await vencimiento.fill(invalido)
    await pagar.click()
    await expect(page.getByText('Usa MM/AA con un mes del 01 al 12')).toBeVisible()
  }
  // No deja escribir de más: solo MMAA, con la diagonal puesta por el campo (#490).
  await vencimiento.fill('12/3000000000')
  await expect(vencimiento).toHaveValue('12/30')
  await vencimiento.fill('11/26')
  await pagar.click()
  await expect(page.getByText('La tarjeta está vencida')).toBeVisible()
  expect(cargaSdk).toBe(0)

  await vencimiento.fill('1226')
  await expect(vencimiento).toHaveValue('12/26')
  const solicitud = page.waitForRequest((r) => r.url().endsWith(`/tramites/${FOLIO}/pagos`) && r.method() === 'POST')
  await pagar.click()
  expect((await solicitud).postDataJSON()).toEqual({ metodo: 'card', source_id: 'token-demo', device_session_id: 'sesion-demo' })
  await expect(page.locator('body')).toHaveAttribute('data-vencimiento-prueba', '12/26')
  await expect(page.locator('body')).toHaveAttribute('data-numero-prueba', '4111111111111111')
})

test('RF-PAG-03 · generar el cargo SPEI oculta el selector y muestra la CLABE en pantalla', async ({ page }) => {
  await simularApi(page)
  await page.goto(RUTA)
  await page.getByRole('radio', { name: /Transferencia SPEI/ }).check()
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
  await expect(page.getByText('000000000000000001')).toBeVisible()
  await expect(page.getByRole('heading', { name: '¿Cómo quieres pagar?' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Pagar \$969\.98/ })).toHaveCount(0)
  await expect(page.getByText('Generamos tu CLABE para transferencia SPEI')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Pago en curso' })).toBeInViewport()
  await expect(page.getByText('000000000000000001')).toBeInViewport()
  await expect(page.getByRole('button', { name: 'Usar otra forma de pago' })).toBeVisible()
  // RF-PAG-01: con la orden pendiente se puede imprimir.
  await expect(page.getByRole('link', { name: /Orden de pago/ })).toHaveAttribute('href', '/api/v1/tramites/CAT-2026-000005/orden-pago')
})

test('RF-PAG-03 · generar referencia en tienda funciona en móvil y deja las instrucciones en pantalla', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await simularApi(page)
  const cargoTienda = {
    openpay_id: 'trtienda0000000000002',
    metodo: 'store',
    estado: 'in_progress',
    monto: '969.98',
    referencia: '9988776655443322',
    url_comprobante: 'https://sandbox-dashboard.openpay.mx/paynet-pdf/demo',
    creado_en: '2026-11-13T21:45:00Z',
  }
  let estadoPago: object = sinCargo
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: estadoPago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => {
    estadoPago = { ...sinCargo, orden: conCargo.orden, cargos: [cargoTienda] }
    return r.fulfill({ status: 201, json: { ...cargoTienda, url_3ds: null } })
  })
  await page.goto(RUTA)
  await page.getByRole('radio', { name: /Efectivo en tienda/ }).check()
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()

  await expect(page.getByText('Generamos tu referencia para pagar en tienda')).toBeVisible()
  await expect(page.getByRole('heading', { name: '¿Cómo quieres pagar?' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Pagar \$969\.98/ })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Pago en curso' })).toBeInViewport()
  await expect(page.getByText('9988776655443322')).toBeInViewport()
  await expect(page.getByRole('link', { name: /Ver código de barras/ })).toBeVisible()
})

test('RF-PAG-03 · cambiar de forma de pago reutiliza referencias abiertas y elige deterministamente el cargo activo', async ({ page }) => {
  const cargoTienda = {
    openpay_id: 'trtienda0000000000002',
    metodo: 'store',
    estado: 'in_progress',
    monto: '969.98',
    referencia: '9988776655443322',
    url_comprobante: 'https://sandbox-dashboard.openpay.mx/paynet-pdf/demo',
    creado_en: '2026-11-13T21:45:00Z',
  }
  await simularApi(page, { pagoInicial: conCargo })
  let estadoPago: typeof conCargo = conCargo
  let solicitudesPost = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: estadoPago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => {
    solicitudesPost++
    // El backend devuelve los cargos ordenados por pago_id DESC (el más reciente primero).
    estadoPago = { ...conCargo, cargos: [cargoTienda, cargo] }
    return r.fulfill({ status: 201, json: { ...cargoTienda, url_3ds: null } })
  })

  await page.goto(RUTA)
  await expect(page.getByRole('heading', { name: 'Pago en curso' })).toBeVisible()
  await expect(page.getByText('000000000000000001')).toBeVisible()

  // Abrir selector: preselecciona un método distinto a SPEI (tarjeta) sin generar cargos.
  await page.getByRole('button', { name: 'Usar otra forma de pago' }).click()
  await expect(page.getByRole('heading', { name: '¿Cómo quieres pagar?' })).toBeVisible()
  await expect(page.getByRole('radio', { name: /Tarjeta de crédito/ })).toBeChecked()
  await expect(page.getByRole('note').filter({ hasText: 'cancelará localmente' })).toBeVisible()
  expect(solicitudesPost).toBe(0)

  // Volver al pago en curso: reutiliza instrucciones existentes sin llamar al backend ni duplicar toast.
  await page.getByRole('button', { name: 'Volver al pago en curso' }).click()
  await expect(page.getByText('000000000000000001')).toBeVisible()
  await expect(page.getByText('Generamos tu CLABE para transferencia SPEI')).toHaveCount(0)
  expect(solicitudesPost).toBe(0)

  // Elegir SPEI de nuevo y pulsar Pagar: reutiliza la CLABE existente sin POST adicional.
  await page.getByRole('button', { name: 'Usar otra forma de pago' }).click()
  await page.getByRole('radio', { name: /Transferencia SPEI/ }).check()
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
  await expect(page.getByText('000000000000000001')).toBeVisible()
  expect(solicitudesPost).toBe(0)

  // Generar tienda: 1 POST nuevo y muestra las instrucciones de tienda (cargoActivoId = trtienda...).
  await page.getByRole('button', { name: 'Usar otra forma de pago' }).click()
  await page.getByRole('radio', { name: /Efectivo en tienda/ }).check()
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
  expect(solicitudesPost).toBe(1)
  await expect(page.getByText('9988776655443322')).toBeVisible()
  await expect(page.getByText('000000000000000001')).toHaveCount(0)

  // Al recargar con ambos cargos abiertos (SPEI viejo y tienda más reciente), muestra el más reciente.
  await page.reload()
  await expect(page.getByText('9988776655443322')).toBeVisible()
  await expect(page.getByText('000000000000000001')).toHaveCount(0)
})

test('RF-PAG-02 · cambiar de SPEI a tarjeta y completar el pago muestra Pago confirmado', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-09T12:00:00Z'))
  await simularApi(page, { pagoInicial: conCargo })
  await page.route('https://js.openpay.mx/**', (r) =>
    r.fulfill({
      contentType: 'application/javascript',
      body: `
        window.OpenPay = {
          setId() {}, setApiKey() {}, setSandboxMode() {},
          deviceData: { setup() { return 'sesion-demo' } },
          token: { create(_datos, listo) { listo({ data: { id: 'token-demo' } }) } }
        }
      `,
    }),
  )
  let estadoPago: object = conCargo
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: estadoPago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => {
    estadoPago = {
      ...conCargo,
      orden: { ...conCargo.orden, estado: 'pagada' },
      cargos: [
        { ...cargo, estado: 'cancelled' },
        { openpay_id: 'trtarjeta000000000003', metodo: 'card', estado: 'completed', monto: '969.98', referencia: null, url_comprobante: null, creado_en: '2026-11-13T21:50:00Z' },
      ],
      recibo: { folio: 'REC-2026-0000099', uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0060d', cancelado: false },
    }
    return r.fulfill({
      status: 201,
      json: { openpay_id: 'trtarjeta000000000003', metodo: 'card', estado: 'completed', monto: '969.98', referencia: null, url_comprobante: null, url_3ds: null },
    })
  })

  await page.goto(RUTA)
  await expect(page.getByText('000000000000000001')).toBeVisible()
  await page.getByRole('button', { name: 'Usar otra forma de pago' }).click()
  await page.getByLabel('Número de tarjeta').fill('4111111111111111')
  await page.getByLabel('Nombre como aparece en la tarjeta').fill('Usuario Demo')
  await page.getByLabel('Vencimiento').fill('1226')
  await page.getByLabel('CVV').fill('123')

  const solicitud = page.waitForRequest((r) => r.url().endsWith(`/tramites/${FOLIO}/pagos`) && r.method() === 'POST')
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()
  expect((await solicitud).postDataJSON()).toEqual({ metodo: 'card', source_id: 'token-demo', device_session_id: 'sesion-demo' })

  await expect(page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' })).toHaveAttribute('download', 'REC-2026-0000099.pdf')
  await expect(page.getByText('000000000000000001')).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Pago en curso' })).toHaveCount(0)
})

test('RF-PAG-02 · tarjeta en charge_pending no muestra Pago confirmado ni recarga el trámite antes de confirmarse', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-09T12:00:00Z'))
  await simularApi(page, { pagoInicial: conCargo })
  await page.route('https://js.openpay.mx/**', (r) =>
    r.fulfill({
      contentType: 'application/javascript',
      body: `
        window.OpenPay = {
          setId() {}, setApiKey() {}, setSandboxMode() {},
          deviceData: { setup() { return 'sesion-demo' } },
          token: { create(_datos, listo) { listo({ data: { id: 'token-demo' } }) } }
        }
      `,
    }),
  )
  let consultasDetalle = 0
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => {
    consultasDetalle++
    return r.fulfill({ json: detalle })
  })
  const cargoPendiente = {
    openpay_id: 'trtarjeta000000000004',
    metodo: 'card',
    estado: 'charge_pending',
    monto: '969.98',
    referencia: null,
    url_comprobante: null,
    creado_en: '2026-11-13T21:55:00Z',
  }
  let estadoPago: object = conCargo
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: estadoPago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pagos`, (r) => {
    estadoPago = { ...conCargo, orden: { ...conCargo.orden, estado: 'pendiente' }, cargos: [cargoPendiente, cargo] }
    return r.fulfill({ status: 201, json: { ...cargoPendiente, url_3ds: null } })
  })

  await page.goto(RUTA)
  await expect(page.getByText('000000000000000001')).toBeVisible()
  const detalleAntesDePagar = consultasDetalle

  await page.getByRole('button', { name: 'Usar otra forma de pago' }).click()
  await page.getByLabel('Número de tarjeta').fill('4111111111111111')
  await page.getByLabel('Nombre como aparece en la tarjeta').fill('Usuario Demo')
  await page.getByLabel('Vencimiento').fill('1226')
  await page.getByLabel('CVV').fill('123')
  await page.getByRole('button', { name: /Pagar \$969\.98/ }).click()

  await expect(page.getByRole('heading', { name: 'Pago en curso' })).toBeVisible()
  await expect(page.getByText('Por autorizar')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Pago confirmado' })).toHaveCount(0)
  await expect(page.getByText('000000000000000001')).toHaveCount(0)
  expect(consultasDetalle).toBe(detalleAntesDePagar)
})

test('RF-PAG-09 · predial muestra sus propios pasos y en confirmación lleva a Mis recibos', async ({ page }) => {
  await simularApi(page, {
    tipo: 'predial',
    estado: 'emitido',
    eventos: [{ a: 'pagado', creado_en: '2026-12-09T12:00:00Z' }],
    pagoInicial: pagoConfirmado,
  })
  await page.goto(RUTA)
  const pasos = page.getByRole('list', { name: 'Avance del trámite' })
  await expect(pasos.getByRole('listitem')).toContainText(['Bimestres', 'Pago', 'Recibo'])
  await expect(pasos.getByRole('listitem')).toHaveCount(3)
  await expect(page.getByText('Datos del predio')).toHaveCount(0)

  const aviso = page.locator('[data-slot="pago-confirmado"]')
  await expect(aviso).toContainText('Pago confirmado')
  await expect(aviso).toContainText('Tu pago quedó aplicado al adeudo predial.')
  await expect(aviso.getByRole('link', { name: 'Ir a Pagos del predial' })).toHaveAttribute('href', '/recibos')
  await expect(page.getByRole('link', { name: 'Descargar recibo oficial (PDF)' })).toHaveAttribute('href', `/api/v1/tramites/${FOLIO}/recibos/${reciboConfirmado.folio}/pdf`)
  await expect(page.getByRole('link', { name: 'Ver avance del trámite' })).toHaveCount(0)
})
