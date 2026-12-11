import { expect, test, type Page } from '@playwright/test'

// #696: en Zonas y valores, la colonia y la región se eligen con buscador y la manzana nueva se importa con vista previa.

const gestor = { rol: 'GES', nombre: 'Demo Gestor', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['valor:proponer:todos'] }
const colonias = Array.from({ length: 150 }, (_, i) => ({ id: i + 1, nombre: `Colonia ${String(i + 1).padStart(3, '0')} · 96400`, detalle: null }))
colonias[120] = { id: 121, nombre: 'Magnolias · 96536', detalle: null }

async function simular(page: Page) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/valores/catalogo', (r) =>
    r.fulfill({ json: { colonias, tipologias: [], regiones: [{ id: 9, nombre: 'Región 01-001', detalle: 'urbana' }], servicios: [] } }),
  )
}

test('#696 · la colonia del valor de suelo se busca escribiendo', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/valores')
  await page.getByRole('button', { name: 'Valor de suelo' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Valor de suelo' })
  await dialogo.getByRole('combobox', { name: 'Colonia' }).click()
  await dialogo.getByRole('searchbox', { name: 'Buscar colonia' }).fill('magno')
  await expect(dialogo.getByRole('option')).toHaveCount(1)
  await dialogo.getByRole('option', { name: /Magnolias/ }).click()
  await expect(dialogo.getByRole('combobox', { name: 'Colonia: Magnolias · 96536' })).toBeVisible()
})

test('#696 · la manzana nueva se importa con un botón y vista previa antes de proponerla', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/valores')
  await expect(page.getByRole('button', { name: 'Proponer manzana' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Importar manzana (KML o CSV)' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Importar manzana' })
  await dialogo.getByLabel('O pega el cuadro de construcción').fill('x,y\n344600,2006360\n344640,2006360\n344640,2006400\n344600,2006400')
  await dialogo.getByRole('button', { name: 'Usar este trazo' }).click()
  await expect(dialogo).toBeHidden()
  await page.getByRole('button', { name: 'Proponer manzana' }).click()
  await expect(page.getByRole('dialog', { name: 'Nueva manzana' }).getByText('Polígono de 4 vértices.')).toBeVisible()
})
