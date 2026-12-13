import { expect, test } from '@playwright/test'

// Catálogos: al agregar un día inhábil, la pantalla avisa que quedó guardado. API simulada.
const manana = (() => {
  const d = new Date(`${new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })}T12:00:00`)
  d.setDate(d.getDate() + 3)
  return d.toISOString().slice(0, 10)
})()

test('agregar un día inhábil muestra el aviso', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['catalogo:administrar:todos'] } }),
  )
  void page.route('**/api/v1/catalogos', (r) =>
    r.fulfill({ json: { elementos: [{ clave: 'dia_inhabil', nombre: 'Días inhábiles', registros: 0 }], total: 1 } }),
  )
  const enviados: unknown[] = []
  void page.route('**/api/v1/catalogos/dia_inhabil**', (r) => {
    if (r.request().method() === 'POST') {
      enviados.push(r.request().postDataJSON())
      return r.fulfill({ status: 204 })
    }
    return r.fulfill({ json: { clave: 'dia_inhabil', nombre: 'Días inhábiles', columnas: ['fecha', 'motivo'], elementos: [], total: 0 } })
  })
  await page.goto('/personal/catalogos?clave=dia_inhabil')
  await page.getByRole('button', { name: 'Agregar día inhábil' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Agregar día inhábil' })
  await dialogo.getByLabel('Fecha').fill(manana)
  await dialogo.getByLabel('Motivo').fill('Día del catastro')
  await dialogo.getByRole('button', { name: /Agregar|Guardar/ }).click()
  await expect(dialogo).toBeHidden()
  await expect(page.getByText('Día inhábil agregado: Día del catastro')).toBeVisible()
  expect(enviados).toEqual([{ fecha: manana, motivo: 'Día del catastro' }])
})
