import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// MIG-4 (#239): la Bandeja filtra por el Gestor que lleva el caso y por la CURP o RFC de la persona. API simulada.
const CURP = 'PEGA900101MVZRRN09'

async function preparar(page: Page, rol: 'GES' | 'DIR') {
  const permisos = rol === 'DIR' ? ['tramite:ver:todos', 'caso:reasignar:todos'] : ['tramite:ver:todos', 'documento:revisar:todos']
  void page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos } }))
  await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [{ id: 7, nombre: 'Gema Gestora', abiertos: 2 }] }))
  const pedidos: URLSearchParams[] = []
  await page.route('**/api/v1/tramites?*', (r) => {
    pedidos.push(new URL(r.request().url()).searchParams)
    return r.fulfill({ json: { elementos: [], total: 0 } })
  })
  await page.goto('/personal/bandeja')
  await expect(page.getByText('No hay trámites con estos filtros.')).toBeVisible()
  return pedidos
}

test('MIG-4 · el Director filtra por Gestor y por CURP sin que la tabla brinque', async ({ page }) => {
  const pedidos = await preparar(page, 'DIR')
  const tabla = page.getByRole('table', { name: 'Bandeja de trámites' })
  await sinBrincos(page, { tabla }, async () => {
    await page.getByLabel('Gestor').click()
    await page.getByRole('option', { name: 'Gema Gestora' }).click()
    await expect.poll(() => pedidos.at(-1)?.get('gestor')).toBe('7')
  })
  await page.getByLabel('CURP o RFC').fill(CURP.toLowerCase())
  await page.getByLabel('CURP o RFC').press('Enter')
  await expect.poll(() => pedidos.at(-1)?.get('persona')).toBe(CURP)
  expect(pedidos.at(-1)?.get('gestor')).toBe('7')
  await expect(page).toHaveURL(new RegExp(`persona=${CURP}`))
})

test('MIG-4 · una CURP inválida no se manda y el Gestor no ve la lista de Gestores', async ({ page }) => {
  const pedidos = await preparar(page, 'GES')
  await expect(page.getByLabel('Gestor')).toHaveCount(0)
  const antes = pedidos.length
  await page.getByLabel('CURP o RFC').fill('XYZ123')
  await page.getByLabel('CURP o RFC').press('Enter')
  await expect(page.getByText('Escribe una CURP de 18 caracteres o un RFC de 12 o 13')).toBeVisible()
  expect(pedidos.length).toBe(antes)
})
