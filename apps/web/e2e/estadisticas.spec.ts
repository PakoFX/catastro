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

test('RF-EST-04 a 06 · pestañas, rango y descargas de reportes a 360 px', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/estadisticas/servicios', (r) => r.fulfill({ json: tablero(5000, 1) }))
  await page.route('**/api/v1/estadisticas/adeudo', (r) => r.fulfill({ json: {
    predios_con_adeudo: 18,
    predios_totales: 32,
    monto_adeudado: '12450.50',
    colonias: [{ colonia_id: 42, colonia: 'Centro', predios_con_adeudo: 18, predios_totales: 32, monto_adeudado: '12450.50' }],
  } }))
  await page.route('**/api/v1/estadisticas/recaudacion**', (r) => {
    const { searchParams } = new URL(r.request().url())
    const desde = searchParams.get('desde') ?? '2026-01'
    const hasta = searchParams.get('hasta') ?? '2026-12'
    const monto = desde === '2026-04' ? '875.50' : '975.50'
    return r.fulfill({ json: { desde, hasta, total_pagos: 2, monto_total: monto, meses: [
      { mes: desde, pagos: 2, monto, metodos: [{ metodo: 'bank_account', pagos: 2, monto }] },
    ] } })
  })
  await page.route('**/api/v1/estadisticas/tramites', (r) => r.fulfill({ json: {
    total_tramites: 4,
    terminados_con_tiempo: 3,
    mediana_dias: 2.5,
    promedio_dias: 3.25,
    desglose: [{ tipo: 'cedula', estado: 'emitido', tramites: 4 }],
  } }))

  await page.goto('/personal/estadisticas?pestana=adeudo')
  await expect(page.getByRole('tab', { name: 'Adeudo' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('heading', { name: 'Mapa de adeudo por colonia' })).toBeVisible()
  await expect(page.getByRole('row', { name: /Centro.*18.*32.*12,450\.50/ })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/adeudo\/csv$/)
  await expect(page.getByRole('link', { name: /Descargar PDF/ })).toHaveAttribute('href', /\/adeudo\/pdf$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)

  await page.getByRole('tab', { name: 'Recaudación' }).click()
  await expect(page).toHaveURL(/pestana=recaudacion/)
  await expect(page.getByLabel('Hasta')).toHaveValue('2026-12')
  await page.getByLabel('Desde').fill('2026-04')
  await page.getByLabel('Hasta').fill('2026-03')
  await page.getByRole('button', { name: 'Aplicar periodo' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'Debe ser igual o posterior al mes inicial.' })).toBeVisible()
  await page.getByLabel('Hasta').fill('2026-05')
  await page.getByRole('button', { name: 'Aplicar periodo' }).click()
  await expect(page.getByRole('row', { name: /2026-04.*Transferencia SPEI.*875\.50/ })).toBeVisible()
  await expect(page.getByRole('row', { name: /Total del periodo.*875\.50/ })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/recaudacion\/csv\?desde=2026-04&hasta=2026-05$/)
  await expect(page.getByRole('link', { name: /Descargar PDF/ })).toHaveAttribute('href', /\/recaudacion\/pdf\?desde=2026-04&hasta=2026-05$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)

  await page.getByRole('tab', { name: 'Trámites' }).click()
  await expect(page).toHaveURL(/pestana=tramites/)
  await expect(page.getByRole('row', { name: /Cédula catastral.*Emitido.*4/ })).toBeVisible()
  await expect(page.getByText('2.5', { exact: true })).toBeVisible()
  await expect(page.getByText('3.25', { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/tramites\/csv$/)
  await expect(page.getByRole('link', { name: /Descargar PDF/ })).toHaveAttribute('href', /\/tramites\/pdf$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)

  await page.getByRole('tab', { name: 'Servicios' }).click()
  await expect(page).toHaveURL(/pestana=servicios/)
  await expect(page.getByText('5,000')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
})
