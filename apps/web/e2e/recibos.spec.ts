import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, permisos: ['predio:ver:propios', 'recibo:subir:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const predio = {
  uuid: A,
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '214',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  cedula_folio: null,
  cedula_vence: null,
}
const recibo = (servicio: string, mes: number, estado: string, origen: string) => ({
  id: servicio === 'predial' ? null : mes,
  servicio,
  proveedor: servicio === 'luz' ? 'Comisión Federal de Electricidad' : servicio === 'agua' ? 'CMAS' : 'Tesorería municipal',
  numero_cuenta: servicio === 'luz' ? '451200987731' : servicio === 'agua' ? '00-118-4402' : predio.clave,
  periodo_inicio: `2026-${String(mes - 1).padStart(2, '0')}-01`,
  periodo_fin: `2026-${String(mes).padStart(2, '0')}-28`,
  fecha_emision: `2026-${String(mes).padStart(2, '0')}-28`,
  fecha_limite: `2026-${String(mes + 1).padStart(2, '0')}-12`,
  consumo: servicio === 'predial' ? null : '412',
  unidad: servicio === 'luz' ? 'kWh' : servicio === 'agua' ? 'm³' : null,
  importe: '689.50',
  estado,
  pagado_en: estado === 'pagado' ? `2026-${String(mes + 1).padStart(2, '0')}-05` : null,
  origen,
  con_archivo: origen === 'carga_ciudadano',
})
const respuesta = (servicio: string) => ({
  servicios: [
    { servicio: 'luz', cuentas: [{ id: 1, servicio: 'luz', proveedor: 'CFE', numero_cuenta: '451200987731' }], ultimo: recibo('luz', 11, 'pendiente', 'convenio_archivo') },
    { servicio: 'agua', cuentas: [{ id: 2, servicio: 'agua', proveedor: 'CMAS', numero_cuenta: '00-118-4402' }], ultimo: recibo('agua', 10, 'pagado', 'carga_ciudadano') },
    { servicio: 'predial', cuentas: [], ultimo: recibo('predial', 11, 'pendiente', 'padron_predial') },
  ],
  elementos: [recibo(servicio, 11, 'pendiente', 'convenio_archivo'), recibo(servicio, 9, 'pagado', 'carga_ciudadano'), recibo(servicio, 7, 'vencido', 'proveedor_simulado')],
  total: 12,
})

test('RF-40 · luz, agua y predial de la vivienda; cambiar de servicio no mueve la pantalla', async ({ page }) => {
  let soltar = () => {}
  const agua = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route(`**/api/v1/predios/${A}/recibos?**`, async (r) => {
    const servicio = new URL(r.request().url()).searchParams.get('servicio') ?? 'luz'
    if (servicio === 'agua') await agua
    await r.fulfill({ json: respuesta(servicio) })
  })
  await page.goto('/recibos')
  await expect(page.getByRole('heading', { name: 'Recibos de la vivienda' })).toBeVisible()
  await expect(page.getByText(/Hidalgo 214, Centro · clave/)).toBeVisible()
  const luz = page.getByRole('button', { name: /^Luz/ })
  await expect(luz).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByRole('cell', { name: 'Convenio', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: /Archivo/ })).toHaveAttribute('href', new RegExp(`/predios/${A}/recibos/9/archivo`))
  await expect(page.getByText('Vencido').first()).toBeVisible()

  await page.getByRole('tab', { name: 'Agua' }).click()
  await sinBrincos(
    page,
    {
      titulo: page.getByRole('heading', { name: 'Recibos de la vivienda' }),
      tarjeta: page.getByRole('button', { name: /^Predial/ }),
      pestanas: page.getByRole('tablist'),
    },
    async () => {
      soltar()
      await expect(page.getByRole('button', { name: /^Agua/ })).toHaveAttribute('aria-pressed', 'true')
      await expect(page.getByRole('cell', { name: /m³/ }).first()).toBeVisible()
    },
  )
  await expect(page).toHaveURL(/servicio=agua/)
  await page.screenshot({ path: 'test-results/recibos.png', fullPage: true })
})

test('RF-41 · el formato del RPU se avisa en su campo sin mover el diálogo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route(`**/api/v1/predios/${A}/recibos?**`, (r) => r.fulfill({ json: respuesta('luz') }))
  await page.goto('/recibos')
  await page.getByRole('button', { name: 'Vincular servicio' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('RPU').fill('123')
  await sinBrincos(
    page,
    { titulo: dialogo.getByRole('heading', { name: 'Vincular servicio' }), enviar: dialogo.getByRole('button', { name: 'Vincular' }) },
    async () => {
      await dialogo.getByRole('button', { name: 'Vincular' }).click()
      await expect(dialogo.getByText('El RPU de CFE son 12 dígitos')).toBeVisible()
    },
  )
})
