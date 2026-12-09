import { readFile } from 'node:fs/promises'

import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios'] }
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
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
}
const iso = (d: Date) => d.toISOString().slice(0, 10)
/** Sin pagar: el último pendiente, uno vencido y uno de 2010 ya prescrito (RF-PAG-09). */
const sinPagar = (anio: number, b: number) =>
  anio === 2026 && b === 6 ? 'pendiente' : anio === 2025 && b === 6 ? 'vencido' : anio === 2010 && b === 1 ? 'prescrito' : null
/** Bimestre `b` (1–6) del año, como lo manda el API (`periodo_fin` es el último día). */
const recibo = (anio: number, b: number) => {
  const inicio = new Date(Date.UTC(anio, 2 * b - 2, 1))
  const fin = new Date(Date.UTC(anio, 2 * b, 0))
  const estado = sinPagar(anio, b)
  return {
    clave: predio.clave,
    periodo_inicio: iso(inicio),
    periodo_fin: iso(fin),
    fecha_emision: iso(inicio),
    fecha_limite: iso(fin),
    importe: '689.50',
    estado: estado ?? 'pagado',
    pagado_en: estado ? null : iso(inicio),
  }
}
/** 2010–2026, del más reciente al más viejo: 102 bimestres, más de una página de 100. */
const historial = Array.from({ length: 17 }, (_, i) => 2026 - i).flatMap((anio) => [6, 5, 4, 3, 2, 1].map((b) => recibo(anio, b)))

test('RF-40 · historial del predial por año, completo aunque pase de una página, y su CSV sin folios', async ({ page }) => {
  let soltar = () => {}
  const primera = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route(`**/api/v1/predios/${A}/recibos?**`, async (r) => {
    const q = new URL(r.request().url()).searchParams
    const pagina = Number(q.get('pagina'))
    const por = Number(q.get('por_pagina'))
    if (pagina === 1) await primera
    await r.fulfill({ json: { elementos: historial.slice((pagina - 1) * por, pagina * por), total: historial.length } })
  })
  await page.goto('/recibos')
  const titulo = page.getByRole('heading', { name: 'Recibos del predial' })
  const anio = page.getByRole('combobox', { name: 'Año' })
  const descargar = page.getByRole('button', { name: 'Descargar CSV' })
  const encabezado = page.getByRole('columnheader', { name: 'Importe' })
  await expect(descargar).toBeDisabled()

  // Cargando → con datos: nada se mueve.
  await sinBrincos(page, { titulo, anio, descargar, encabezado }, async () => {
    soltar()
    await expect(anio).toHaveText('2026')
  })
  await expect(page.getByText(/Hidalgo 214, Centro · clave/)).toBeVisible()
  await expect(page.getByRole('row')).toHaveCount(7) // encabezado + 6 bimestres
  await expect(page.getByText('Pendiente')).toBeVisible()
  await expect(page.getByText(/luz|agua|CFE|CMAS|folio/i)).toHaveCount(0)

  // Un año de la segunda página: el historial llegó completo.
  await sinBrincos(page, { titulo, anio, descargar, encabezado }, async () => {
    await anio.click()
    await page.getByRole('option', { name: '2010' }).click()
    await expect(page.getByText('feb 2010')).toBeVisible()
  })
  await expect(page.getByRole('row')).toHaveCount(7)
  await expect(page).toHaveURL(/anio=2010/)
  await expect(page.getByText('Prescrito')).toBeVisible() // RF-PAG-09: sin pagar hace más de 30 bimestres

  await anio.click()
  await page.getByRole('option', { name: '2025' }).click()
  const [archivo] = await Promise.all([page.waitForEvent('download'), descargar.click()])
  expect(archivo.suggestedFilename()).toBe(`predial-${predio.clave}-2025.csv`)
  const csv = (await readFile(await archivo.path())).toString('utf8')
  const lineas = csv.replace(/^﻿/, '').trim().split('\r\n')
  expect(lineas[0]).toBe('Inicio del periodo,Fin del periodo,Importe,Fecha límite,Estado,Pagado el')
  expect(lineas).toHaveLength(7)
  expect(lineas[1]).toBe('2025-11-01,2025-12-31,689.50,2025-12-31,Vencido,')
  expect(csv).not.toMatch(/folio/i)
  await page.screenshot({ path: 'test-results/recibos.png', fullPage: true })
})
