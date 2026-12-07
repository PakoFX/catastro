import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['estadistica:ver:todos'] }
const nombres = ['Agua potable', 'Drenaje', 'Alumbrado', 'Pavimento', 'Energía eléctrica', 'Banquetas', 'Recolección de basura', 'Transporte público', 'Internet y telefonía']
const tablero = (predios: number, factor: number) => ({
  predios,
  total_servicios: 9,
  umbral: 5,
  calles_bajo_umbral: Math.round(40 * factor),
  cobertura: nombres.map((nombre, i) => ({ servicio: `s${i}`, nombre, porcentaje: 90 * factor - i })),
  colonias: ['Centro', 'Puerto México', 'Petrolera', 'Allende'].map((colonia, k) => ({
    colonia,
    predios: predios / 4,
    porcentajes: nombres.map((_, i) => (98 - 12 * k - i) * factor),
  })),
  calles: Array.from({ length: 10 }, (_, i) => ({ calle: `Calle ${i + 1}`, colonia: 'Allende', predios: 20, servicios: 3 + Math.floor(i / 3) })),
})

test('RF-EST-01 · cambiar el filtro no mueve el tablero', async ({ page }) => {
  let soltar = () => {}
  const respuesta = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/estadisticas/servicios?**', async (r) => {
    const sub = new URL(r.request().url()).searchParams.get('zona') === 'suburbana'
    if (sub) await respuesta
    await r.fulfill({ json: sub ? tablero(1640, 0.7) : tablero(5000, 1) })
  })
  await page.route('**/api/v1/estadisticas/servicios', (r) => r.fulfill({ json: tablero(5000, 1) }))
  await page.goto('/personal/estadisticas')
  await expect(page.getByText('5,000')).toBeVisible()
  await expect(page.getByRole('link', { name: 'CSV' })).toHaveAttribute('href', /\/api\/v1\/estadisticas\/servicios\/csv/)
  await page.getByLabel('Zona').click()
  await page.getByRole('option', { name: 'Suburbana' }).click()
  await sinBrincos(
    page,
    {
      titulo: page.getByRole('heading', { name: 'Servicios por colonia' }),
      cobertura: page.getByRole('heading', { name: 'Cobertura por colonia', exact: true }),
      calles: page.getByRole('heading', { name: 'Calles con menos servicios' }),
    },
    async () => {
      soltar()
      await expect(page.getByText('1,640')).toBeVisible()
    },
  )
  await expect(page).toHaveURL(/zona=suburbana/)
  await expect(page.getByRole('link', { name: 'PDF' })).toHaveAttribute('href', /zona=suburbana/)
  await page.screenshot({ path: 'test-results/estadisticas.png', fullPage: true })
})

test('RF-EST-02 · mapa temático por colonia con selector de servicio', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/estadisticas/servicios**', (r) => r.fulfill({ json: tablero(5000, 1) }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/estadisticas')
  await expect(page.getByRole('heading', { name: 'Mapa de cobertura por colonia' })).toBeVisible()
  await expect(page.getByRole('region', { name: /cobertura de agua potable/ })).toBeVisible()
  await page.getByLabel('Servicio', { exact: true }).click()
  await page.getByRole('option', { name: 'Pavimento' }).click()
  await expect(page.getByRole('region', { name: /cobertura de pavimento/ })).toBeVisible()
})
