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
  const pedidosTramites: URLSearchParams[] = []
  await page.route(/\/api\/v1\/estadisticas\/tramites(\?|$)/, (r) => {
    pedidosTramites.push(new URL(r.request().url()).searchParams)
    return r.fulfill({ json: {
    total_tramites: 4,
    terminados_con_tiempo: 3,
    mediana_dias: 2.5,
    promedio_dias: 3.25,
    desglose: [{ tipo: 'cedula', estado: 'emitido', tramites: 4 }],
  } })
  })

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
  // #653: rango de fechas de solicitud (RF-EST-06).
  await page.getByLabel('Solicitados desde').fill('2026-03-01')
  await page.getByLabel('Hasta').fill('2026-02-01')
  await page.getByRole('button', { name: 'Aplicar fechas' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'Debe ser igual o posterior a la fecha inicial.' })).toBeVisible()
  await page.getByLabel('Hasta').fill('2026-03-31')
  await page.getByRole('button', { name: 'Aplicar fechas' }).click()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/tramites\/csv\?desde=2026-03-01&hasta=2026-03-31$/)
  expect(pedidosTramites.at(-1)?.get('desde')).toBe('2026-03-01')
  await page.getByRole('button', { name: 'Quitar fechas' }).click()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/tramites\/csv$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)

  await page.getByRole('tab', { name: 'Servicios' }).click()
  await expect(page).toHaveURL(/pestana=servicios/)
  await expect(page.getByText('5,000')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
})

test('RF-EST-04 · #597 · contribuyentes por estado del predial con filtro, mapa y descargas', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const grupos = [
    { grupo: 'al_corriente', etiqueta: 'Al corriente', contribuyentes: 40, predios: 45, monto_adeudado: '0.00' },
    { grupo: 'vencidos', etiqueta: 'Vencidos (< 1 año)', contribuyentes: 8, predios: 9, monto_adeudado: '1500.00' },
    { grupo: 'un_anio', etiqueta: '1 año', contribuyentes: 5, predios: 6, monto_adeudado: '3200.50' },
    { grupo: 'dos_anios', etiqueta: '2 a 4 años', contribuyentes: 3, predios: 4, monto_adeudado: '6400.00' },
    { grupo: 'cinco_anios', etiqueta: '5 años', contribuyentes: 2, predios: 2, monto_adeudado: '9800.00' },
  ]
  const todos = [
    { nombre: 'Ana Pérez García', colonia: 'Centro', predios: 2, bimestres_adeudo: 7, antiguedad_bimestres: 7, grupo: 'un_anio', etiqueta_grupo: '1 año', monto_adeudado: '1200.50' },
    { nombre: 'Luis Gómez', colonia: 'Petrolera', predios: 1, bimestres_adeudo: 30, antiguedad_bimestres: 30, grupo: 'cinco_anios', etiqueta_grupo: '5 años', monto_adeudado: '5100.00' },
  ]
  await page.route('**/api/v1/estadisticas/contribuyentes-predial**', (r) => {
    const grupo = new URL(r.request().url()).searchParams.get('grupo')
    const filtrados = grupo ? todos.filter((e) => e.grupo === grupo) : todos
    return r.fulfill({
      json: {
        grupo,
        grupos,
        colonias: [{ colonia_id: 42, colonia: 'Centro', contribuyentes: filtrados.length, predios: 2, monto_adeudado: '1200.50' }],
        elementos: filtrados,
        total: filtrados.length,
      },
    })
  })

  await page.goto('/personal/estadisticas?pestana=contribuyentes')
  await expect(page.getByRole('tab', { name: 'Contribuyentes' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('heading', { name: 'Contribuyentes por estado del predial' })).toBeVisible()
  await expect(page.getByRole('row', { name: /Ana Pérez García.*Centro.*1 año/ })).toBeVisible()
  await expect(page.getByRole('row', { name: /Luis Gómez.*Petrolera.*5 años/ })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/contribuyentes-predial\/csv$/)
  await expect(page.getByRole('link', { name: /Descargar PDF/ })).toHaveAttribute('href', /\/contribuyentes-predial\/pdf$/)

  await page.getByRole('button', { name: /1 año.*5.*6 predios/ }).click()
  await expect(page).toHaveURL(/grupo=un_anio/)
  await expect(page.getByRole('heading', { name: 'Mapa por colonia · 1 año' })).toBeVisible()
  await expect(page.getByRole('row', { name: /Ana Pérez García/ })).toBeVisible()
  await expect(page.getByRole('row', { name: /Luis Gómez/ })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Descargar CSV' })).toHaveAttribute('href', /\/contribuyentes-predial\/csv\?grupo=un_anio$/)
  await expect(page.getByRole('link', { name: /Descargar PDF/ })).toHaveAttribute('href', /\/contribuyentes-predial\/pdf\?grupo=un_anio$/)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
})

test('RF-EST-01 · en teléfono la cobertura enseña los cuatro servicios de cada colonia y las primeras 20', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const muchas = {
    ...tablero(5000, 1),
    colonias: Array.from({ length: 30 }, (_, k) => ({ colonia: `Colonia ${k + 1}`, predios: 100, porcentajes: nombres.map((_, i) => 90 - i) })),
  }
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/estadisticas/servicios**', (r) => r.fulfill({ json: muchas }))
  await page.goto('/personal/estadisticas')
  const cobertura = page.getByRole('region', { name: 'Cobertura de servicios por colonia' })
  const fila = cobertura.getByRole('row', { name: /Colonia 1\b/ })
  await expect(fila).toBeVisible()
  // Los cuatro servicios caben a lo ancho, sin desplazar.
  for (const celda of await fila.getByRole('cell').all()) {
    const caja = (await celda.boundingBox())!
    expect(caja.x + caja.width).toBeLessThanOrEqual(360)
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
  await expect(cobertura.getByRole('row', { name: /Colonia 21\b/ })).toHaveCount(0)
  await cobertura.getByRole('button', { name: 'Ver las 10 colonias restantes' }).click()
  await expect(cobertura.getByRole('row', { name: /Colonia 30\b/ })).toBeVisible()
  // La tabla de calles va en tarjetas: los servicios disponibles no se cortan.
  const servicios = page.getByText('3 de 9').first()
  await servicios.scrollIntoViewIfNeeded()
  const caja = (await servicios.boundingBox())!
  expect(caja.x + caja.width).toBeLessThanOrEqual(360)
})
