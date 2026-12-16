import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// RF-COB-01 · el Gestor propone y el Director decide antes de que alguien trace. API simulada.
const FOLIO = 'CAT-2026-000777'
const detalle = {
  folio: FOLIO,
  tipo: 'alta',
  estado: 'en_revision',
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  eventos: [{ de: 'recibido', a: 'en_revision', motivo: null, creado_en: '2026-11-13T10:00:00Z' }],
  requisitos: [],
}
const tarifas = [
  { tarifa_id: 11, concepto: 'Plano catastral', monto: '500.00', por_unidad: false },
  { tarifa_id: 12, concepto: 'Plano: cada 100 m² adicionales', monto: '50.00', por_unidad: true },
]
const propuesta = { estado: 'por_autorizar', monto: '650.00', conceptos: [{ descripcion: 'Plano catastral', monto: '500.00' }], observaciones: null }

function sugerencia(superficie: string, bloques: number, importe: string, total: string) {
  return {
    superficie_declarada_m2: superficie,
    renglones: [
      { tarifa_id: 11, cantidad: 1, importe: '500.00' },
      ...(bloques ? [{ tarifa_id: 12, cantidad: bloques, importe }] : []),
    ],
    total,
  }
}

async function simular(page: Page, rol: string, permisos: string[], inicial: object, tramite: object = detalle) {
  const envios: unknown[] = []
  let cobros = inicial
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', ...permisos] } }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { asignado: null, mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/cobros**`, (r) => {
    if (r.request().method() === 'POST') {
      const cuerpo = r.request().postDataJSON()
      envios.push(cuerpo)
      if (cuerpo.renglones?.some((r: { tarifa_id: number; cantidad: number }) => r.tarifa_id === 12 && r.cantidad === 4)) {
        return r.fulfill({ status: 422, json: {
          type: 'validacion-fallida', title: 'Hay datos por corregir', status: 422,
          campos: { renglones: 'La superficie declarada admite como máximo 3 bloques adicionales' },
        } })
      }
      cobros = { listo: false, tarifas, avisos: [], propuesta: r.request().url().endsWith('/decision') ? { ...propuesta, estado: 'pendiente' } : propuesta }
    }
    return r.fulfill({ json: cobros })
  })
  return envios
}

test('#1123 · el Gestor abre el mapa de la subdivisión con el folio del trámite', async ({ page }) => {
  await simular(page, 'GES', ['predio:trazar:ot'], {}, {
    ...detalle, tipo: 'subdivision', estado: 'pagado', orden: { id: 42, estado: 'abierta' },
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const mapa = page.getByRole('link', { name: 'Trazar en el mapa' })
  await expect(mapa).toBeInViewport()
  await expect(mapa).toHaveAttribute('href', `/personal/ordenes/42?folio=${FOLIO}`)
})

test('el aviso «Ya puedes trazar» abre directo el mapa de la orden', async ({ page }) => {
  await simular(page, 'GES', ['predio:trazar:ot'], {}, {
    ...detalle, tipo: 'subdivision', estado: 'pagado', orden: { id: 42, estado: 'abierta' },
  })
  await page.route('**/api/v1/ordenes/42**', (r) => r.fulfill({ status: 404, json: { title: 'No existe', status: 404 } }))
  await page.goto(`/personal/bandeja/${FOLIO}?trazar=true`)
  await expect(page).toHaveURL(`/personal/ordenes/42?folio=${FOLIO}`)
})

test('con «trazar» pero sin orden abierta, se queda en el expediente', async ({ page }) => {
  await simular(page, 'GES', ['predio:trazar:ot'], {}, { ...detalle, tipo: 'subdivision', orden: null })
  await page.goto(`/personal/bandeja/${FOLIO}?trazar=true`)
  await expect(page.getByText('El mapa se abre al confirmar la visita')).toBeVisible()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}?trazar=true`)
})

test('#1123 · sin orden se indica cuándo se abre el mapa', async ({ page }) => {
  await simular(page, 'GES', ['predio:trazar:ot'], {}, { ...detalle, tipo: 'subdivision', orden: null })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('El mapa se abre al confirmar la visita')).toBeVisible()
  await expect(page.getByRole('link', { name: /en el mapa/ })).toHaveCount(0)
})

test('#1139 · sin superficie declarada se sugiere solo el plano base', async ({ page }) => {
  await simular(page, 'GES', ['cobro:proponer:todos'], {
    listo: true, tarifas, avisos: [], propuesta: null, sugerencia: { ...sugerencia('', 0, '', '500.00'), superficie_declarada_m2: null },
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Cobro sugerido sin superficie declarada')).toBeVisible()
  await expect(page.getByText(/se cobra solo el plano base/)).toBeVisible()
  await expect(page.getByText('Total sugerido $500.00')).toBeVisible()
})

test('RF-COB-01 · el Gestor usa la sugerencia y corrige un exceso antes de proponer', async ({ page }) => {
  const envios = await simular(page, 'GES', ['cobro:proponer:todos'], {
    listo: true, tarifas, avisos: [], propuesta: null, sugerencia: sugerencia('1250.00', 3, '150.00', '650.00'),
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Total sugerido $650.00')).toBeVisible()
  await expect(page.getByText(/Una fracción cuenta como un bloque completo/)).toBeVisible()
  await page.getByRole('button', { name: 'Usar sugerencia' }).click()
  // #1119: el plano lleva el importe sugerido; los bloques, su cantidad.
  await expect(page.getByLabel(/Plano catastral/)).toHaveValue('500.00')
  await expect(page.getByLabel(/cada 100 m²/)).toHaveValue('3')
  expect(envios).toEqual([])

  await page.getByLabel(/cada 100 m²/).fill('4')
  await page.getByRole('button', { name: 'Proponer cobros' }).click()
  await expect(page.getByText('La superficie declarada admite como máximo 3 bloques adicionales')).toBeVisible()
  await page.getByRole('button', { name: 'Usar sugerencia' }).click()
  const titulo = page.getByRole('heading', { name: 'Cobros' })
  await sinBrincos(page, { titulo }, async () => {
    await page.getByRole('button', { name: 'Proponer cobros' }).click()
    await expect(page.getByText('En espera del Director · $650.00')).toBeVisible()
  })
  expect(envios).toEqual([
    { renglones: [{ tarifa_id: 11, importe: '500.00' }, { tarifa_id: 12, cantidad: 4 }] },
    { renglones: [{ tarifa_id: 11, importe: '500.00' }, { tarifa_id: 12, cantidad: 3 }] },
  ])
  await expect(page.getByRole('button', { name: 'Autorizar' })).toHaveCount(0)
})

for (const caso of [
  { superficie: '1000.00', bloques: 0, importe: '0.00', total: '500.00' },
  { superficie: '1000.01', bloques: 1, importe: '50.00', total: '550.00' },
]) {
  test(`RF-COB-01 · distingue la sugerencia para ${caso.superficie} m²`, async ({ page }) => {
    const envios = await simular(page, 'GES', ['cobro:proponer:todos'], {
      listo: true, tarifas, avisos: [], propuesta: null, sugerencia: sugerencia(caso.superficie, caso.bloques, caso.importe, caso.total),
    })
    await page.goto(`/personal/bandeja/${FOLIO}`)
    await expect(page.getByText(`Total sugerido $${caso.total}`)).toBeVisible()
    await page.getByRole('button', { name: 'Usar sugerencia' }).click()
    await expect(page.getByLabel(/cada 100 m²/)).toHaveValue(caso.bloques > 0 ? String(caso.bloques) : '')
    expect(envios).toEqual([])
  })
}

test('RF-COB-01 · el Director autoriza y devolver exige motivo', async ({ page }) => {
  const envios = await simular(page, 'DIR', ['cobro:autorizar:todos'], { listo: false, tarifas, avisos: [], propuesta })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  // #1174: al Director le toca decidir los cobros, no proponerlos.
  await expect(page.getByRole('status').filter({ hasText: 'Qué falta' })).toHaveText('Qué falta: Te toca: autorizar, devolver o rechazar los cobros propuestos.')
  await page.getByRole('button', { name: 'Devolver' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Devolver' }).click()
  await expect(page.getByRole('dialog').getByText(/al menos 5 caracteres/)).toBeVisible()
  expect(envios).toEqual([])
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Autorizados; falta el pago · $650.00')).toBeVisible()
  expect(envios).toEqual([{ decision: 'autoriza' }])
})

test('#490 · el Director ve qué no cuadra y el trazo, pero puede autorizar igual', async ({ page }) => {
  const aviso = 'El lote trazado mide 1,208.33 m², 9.8 veces los 123.00 m² de la escritura. Revisa el trazo antes de autorizar.'
  const envios = await simular(page, 'DIR', ['cobro:autorizar:todos', 'movimiento:autorizar:alta'], {
    listo: false, tarifas, ot_id: 7, avisos: [{ clave: 'superficie', mensaje: aviso }], propuesta,
  }, { ...detalle, orden: { id: 7, estado: 'por_autorizar' } })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const avisos = page.getByRole('region', { name: 'Revisa antes de decidir' })
  await expect(avisos.getByRole('listitem')).toHaveText(aviso)
  await expect(page.getByRole('link', { name: 'Revisar el trazo en el mapa' })).toHaveAttribute('href', `/personal/ordenes/7?folio=${FOLIO}`)
  await expect(page.getByRole('link', { name: 'Ver el trazo en el mapa' })).toHaveAttribute('href', `/personal/ordenes/7?folio=${FOLIO}`)
  // Solo sugiere: Autorizar no se bloquea.
  await page.getByRole('button', { name: 'Autorizar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Autorizar' }).click()
  await expect(page.getByText('Autorizados; falta el pago · $650.00')).toBeVisible()
  expect(envios).toEqual([{ decision: 'autoriza' }])
})

test('KAT-23: los importes empiezan vacíos, muestran subtotales y piden confirmar un monto alto', async ({ page }) => {
  const envios = await simular(page, 'GES', ['cobro:proponer:todos'], {
    listo: true, tarifas, avisos: [], propuesta: { ...propuesta, estado: 'cancelada', observaciones: 'Ajustar la cantidad de planos' },
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText(/Motivo de la devoluci.n: Ajustar la cantidad de planos/)).toBeVisible()
  const cantidad = page.getByRole('textbox', { name: 'Importe (MXN) Plano catastral' })
  await expect(cantidad).toHaveValue('')
  await cantidad.pressSequentially('500')
  await expect(cantidad).toHaveValue('500')
  const renglon = cantidad.locator('..')
  await expect(renglon.getByText('$500.00', { exact: true })).toBeVisible()
  const total = page.getByText('Total estimado', { exact: true }).locator('..')
  await expect(total).toContainText('$500.00')
  await cantidad.fill('')
  await expect(total).toContainText('$0.00')
  await cantidad.fill('10,000')
  await expect(total).toContainText('$10,000.00')
  await page.getByRole('button', { name: 'Proponer cobros' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Confirmar total de cobros' })
  await expect(dialogo).toContainText('$10,000.00')
  expect(envios).toEqual([])
  await dialogo.getByRole('button', { name: 'Volver a revisar' }).click()
  await expect(cantidad).toHaveValue('10,000')
  await page.getByRole('button', { name: 'Proponer cobros' }).click()
  await dialogo.getByRole('button', { name: 'Confirmar y proponer' }).click()
  await expect(page.getByText('En espera del Director', { exact: false })).toBeVisible()
  expect(envios).toEqual([{ renglones: [{ tarifa_id: 11, importe: '10000.00' }] }])
})

test('RF-COB-01 · un alta ciudadana a la que el Gestor pidió el documento de exento sí lleva cobros', async ({ page }) => {
  await simular(page, 'GES', ['cobro:proponer:todos'], { listo: true, tarifas, avisos: [], propuesta: null })
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: {
    ...detalle,
    de_oficio: false,
    requisitos: [{ clave: 'DOCUMENTO_EXENTO', nombre: 'Documento que acredita el bien', obligatorio: true, condicion: 'Pedido por el Gestor', documento: null }],
  } }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('button', { name: 'Proponer cobros' })).toBeVisible()
})

test('#1042 · una cantidad con decimales o negativa dice por qué y no deja proponer', async ({ page }) => {
  await simular(page, 'GES', ['cobro:proponer:todos'], { listo: true, tarifas, avisos: [], propuesta: null })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const cantidad = page.getByRole('spinbutton', { name: 'Cantidad de bloques Plano: cada 100 m² adicionales' })
  const proponer = page.getByRole('button', { name: 'Proponer cobros' })
  await expect(page.getByText('Escribe el importe (o la cantidad) de al menos un concepto.')).toBeVisible()
  await expect(proponer).toBeDisabled()
  await cantidad.fill('1.5')
  await expect(page.getByText('Escribe un número entero, sin decimales.')).toBeVisible()
  await expect(cantidad).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByText('Corrige lo marcado en rojo.')).toBeVisible()
  await expect(proponer).toBeDisabled()
  await cantidad.fill('-2')
  await expect(page.getByText('La cantidad no puede ser negativa.')).toBeVisible()
  await cantidad.fill('2')
  await expect(page.getByText(/sin decimales|negativa|Corrige lo marcado/)).toHaveCount(0)
  await expect(proponer).toBeEnabled()
})

// #1119: el Gestor escribe cuánto se cobra; «Sugerir precio» lo llena con la tarifa y lo puede cambiar.
test('#1119 · el Gestor escribe el importe o usa «Sugerir precio»', async ({ page }) => {
  const envios = await simular(page, 'GES', ['cobro:proponer:todos'], { listo: true, tarifas, avisos: [], propuesta: null })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const importe = page.getByRole('textbox', { name: 'Importe (MXN) Plano catastral' })
  await expect(page.getByText('Tarifa de referencia: $500.00')).toBeVisible()
  await expect(page.getByText('$50.00 por bloque')).toBeVisible()
  await importe.fill('10.555')
  await expect(page.getByText('Escribe el importe en pesos, con hasta dos decimales.')).toBeVisible()
  await expect(importe).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByRole('button', { name: 'Proponer cobros' })).toBeDisabled()
  await page.getByRole('button', { name: 'Sugerir precio' }).click()
  await expect(importe).toHaveValue('500.00')
  await importe.fill('735.5')
  const total = page.getByText('Total estimado', { exact: true }).locator('..')
  await expect(total).toContainText('$735.50')
  await page.getByRole('button', { name: 'Proponer cobros' }).click()
  await expect(page.getByText('En espera del Director', { exact: false })).toBeVisible()
  expect(envios).toEqual([{ renglones: [{ tarifa_id: 11, importe: '735.50' }] }])
  // #1174: «Qué falta» ya no pide proponerlos: esperan al Director.
  await expect(page.getByRole('status').filter({ hasText: 'Qué falta' })).toHaveText('Qué falta: Espera a Dirección: autoriza los cobros propuestos.')
})
