import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// RF-MOV-12 · Historial del predio en Mis predios: dueños y movimientos al abrirlo, sin mover la ficha. API simulada.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const mio = {
  uuid: A,
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  cedula_folio: null,
  cedula_vence: null,
}
const ficha = {
  ...mio,
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '0.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'EVA SOTO',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
}
const historial = {
  duenos: [
    { nombre: 'Eva Soto', porcentaje: '100.00', desde: '2024-05-01', hasta: null, folio: 'CAT-2024-000123' },
    { nombre: 'Juan P. L.', porcentaje: '100.00', desde: '2015-01-01', hasta: '2024-05-01', folio: null },
  ],
  movimientos: [
    { tipo: 'cambio_zona', estado: 'emitido', rol: 'objeto', solicitado_en: '2025-01-10T16:00:00Z', resuelto_en: '2025-01-20T16:00:00Z', folio: null },
    {
      tipo: 'cambio_propietario',
      estado: 'emitido',
      rol: 'objeto',
      solicitado_en: '2024-04-01T16:00:00Z',
      resuelto_en: '2024-05-01T18:00:00Z',
      folio: 'CAT-2024-000123',
    },
  ],
}

test('RF-MOV-12 · el historial del predio se abre bajo la ficha sin mover nada', async ({ page }) => {
  let soltar = () => {}
  const respuesta = new Promise<void>((r) => (soltar = r))
  let pedidos = 0
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route(`**/api/v1/predios/${A}/historial`, async (r) => {
    pedidos++
    await respuesta
    await r.fulfill({ json: historial })
  })
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))

  await page.goto('/mis-predios')
  const titulo = page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })
  await expect(titulo).toBeVisible({ timeout: 15_000 })
  const resumen = page.getByText('Historial del predio', { exact: true })
  await resumen.scrollIntoViewIfNeeded()
  expect(pedidos).toBe(0) // cerrado no consulta

  // Abrir: carga en su lugar; la ficha de arriba no se mueve.
  await sinBrincos(page, { titulo, resumen }, async () => {
    await resumen.click()
    await expect(page.getByLabel('Cargando dueños')).toBeVisible()
  })
  await sinBrincos(page, { titulo, resumen }, async () => {
    soltar()
    await expect(page.getByRole('group').getByText('Juan P. L.')).toBeVisible()
  })

  const caja = page.getByRole('group').filter({ has: resumen })
  await expect(caja.getByText('Eva Soto')).toBeVisible()
  await expect(caja.getByText(/1 de enero de 2015 – 1 de mayo de 2024/)).toBeVisible()
  await expect(caja.getByText(/1 de mayo de 2024 – a la fecha · CAT-2024-000123/)).toBeVisible()
  await expect(caja.getByText('Cambio de zona')).toBeVisible()
  await expect(caja.getByText('Cambio de propietario')).toBeVisible()
  await expect(caja.getByRole('heading', { name: 'Movimientos', level: 3 })).toBeVisible()
  expect(pedidos).toBe(1)
})
