import { expect, test } from '@playwright/test'

// Catálogos: el Administrador registra un periodo de días inhábiles (#929). API simulada.
const hoy = new Date(`${new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })}T12:00:00Z`)
const mas = (dias: number) => new Date(hoy.getTime() + dias * 86_400_000).toISOString().slice(0, 10)

test.beforeEach(({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['catalogo:administrar:todos'] } }),
  )
  void page.route('**/api/v1/catalogos', (r) =>
    r.fulfill({ json: { elementos: [{ clave: 'dia_inhabil', nombre: 'Días inhábiles', registros: 0 }], total: 1 } }),
  )
})

test('registrar un periodo manda desde, hasta y motivo, y avisa cuántos días quedaron', async ({ page }) => {
  const enviados: unknown[] = []
  void page.route('**/api/v1/catalogos/dia_inhabil**', (r) => {
    if (r.request().method() === 'POST') {
      enviados.push(r.request().postDataJSON())
      return r.fulfill({ status: 201, json: { desde: mas(3), hasta: mas(9), motivo: 'Vacaciones del personal', dias: [mas(3), mas(4), mas(5)] } })
    }
    return r.fulfill({ json: { clave: 'dia_inhabil', nombre: 'Días inhábiles', columnas: ['fecha', 'motivo'], elementos: [], total: 0 } })
  })
  await page.goto('/personal/catalogos?clave=dia_inhabil')
  await page.getByRole('button', { name: 'Agregar periodo inhábil' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Agregar periodo inhábil' })
  await dialogo.getByLabel('Desde').fill(mas(3))
  await dialogo.getByLabel('Hasta').fill(mas(9))
  await dialogo.getByLabel('Motivo').fill('Vacaciones del personal')
  await dialogo.getByRole('button', { name: 'Agregar periodo' }).click()
  await expect(dialogo).toBeHidden()
  await expect(page.getByText('Periodo inhábil agregado: Vacaciones del personal (3 días)')).toBeVisible()
  expect(enviados).toEqual([{ desde: mas(3), hasta: mas(9), motivo: 'Vacaciones del personal' }])
})

test('un rango al revés o de más de 31 días no se envía', async ({ page }) => {
  let posts = 0
  void page.route('**/api/v1/catalogos/dia_inhabil**', (r) => {
    if (r.request().method() === 'POST') {
      posts += 1
      return r.fulfill({ status: 201, json: { desde: mas(3), hasta: mas(4), motivo: 'x', dias: [] } })
    }
    return r.fulfill({ json: { clave: 'dia_inhabil', nombre: 'Días inhábiles', columnas: ['fecha', 'motivo'], elementos: [], total: 0 } })
  })
  await page.goto('/personal/catalogos?clave=dia_inhabil')
  await page.getByRole('button', { name: 'Agregar periodo inhábil' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Agregar periodo inhábil' })
  await dialogo.getByLabel('Motivo').fill('Vacaciones del personal')
  await dialogo.getByLabel('Desde').fill(mas(10))
  await dialogo.getByLabel('Hasta').fill(mas(5))
  await dialogo.getByRole('button', { name: 'Agregar periodo' }).click()
  await expect(dialogo.getByText('No puede ser antes de la fecha inicial')).toBeVisible()
  await dialogo.getByLabel('Hasta').fill(mas(10 + 31))
  await dialogo.getByRole('button', { name: 'Agregar periodo' }).click()
  await expect(dialogo.getByText('Un periodo dura como máximo 31 días')).toBeVisible()
  expect(posts).toBe(0)
})
