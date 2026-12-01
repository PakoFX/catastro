import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, permisos: ['predio:ver:propios'] }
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
const recibo = (anio: number, estado: string) => ({
  clave: predio.clave,
  periodo_inicio: `${anio}-09-01`,
  periodo_fin: `${anio}-10-31`,
  fecha_emision: `${anio}-09-01`,
  fecha_limite: `${anio}-10-31`,
  importe: '689.50',
  estado,
  pagado_en: estado === 'pagado' ? `${anio}-09-05` : null,
})

test('RF-40 · recibos del predial sin luz ni agua; cambiar de página no mueve la pantalla', async ({ page }) => {
  let soltar = () => {}
  const segunda = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route(`**/api/v1/predios/${A}/recibos?**`, async (r) => {
    const pagina = Number(new URL(r.request().url()).searchParams.get('pagina'))
    if (pagina === 2) await segunda
    await r.fulfill({
      json: { elementos: pagina === 2 ? [recibo(2024, 'pagado'), recibo(2023, 'pagado')] : [recibo(2026, 'pendiente'), recibo(2025, 'vencido')], total: 12 },
    })
  })
  await page.goto('/recibos')
  const titulo = page.getByRole('heading', { name: 'Recibos del predial' })
  await expect(titulo).toBeVisible()
  await expect(page.getByText(/Hidalgo 214, Centro · clave/)).toBeVisible()
  await expect(page.getByText('Vencido').first()).toBeVisible()
  await expect(page.getByText(/luz|agua|CFE|CMAS/i)).toHaveCount(0)

  await page.getByRole('button', { name: /siguiente/i }).click()
  await sinBrincos(page, { titulo, tabla: page.getByRole('columnheader', { name: 'Importe' }) }, async () => {
    soltar()
    await expect(page.getByText('oct 2024')).toBeVisible()
  })
  await page.screenshot({ path: 'test-results/recibos.png', fullPage: true })
})
