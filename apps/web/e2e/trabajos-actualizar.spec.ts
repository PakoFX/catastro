import { expect, test } from '@playwright/test'

// #769: «Actualizar» en Trabajos en cola se nota: se deshabilita mientras consulta y la hora cambia al terminar. API simulada.
test('#769 · «Actualizar» se deshabilita mientras consulta y dice a qué hora quedó', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'ADM', permisos: ['trabajo:administrar:todos'], elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
  let lento = false
  let soltar = () => {}
  await page.route('**/api/v1/trabajos/resumen', (r) => r.fulfill({
    json: { pendiente: 0, en_curso: 0, fallido: 0, terminado: 3, descartado: 0 },
  }))
  await page.route('**/api/v1/trabajos?**', async (r) => {
    if (lento) await new Promise<void>((listo) => { soltar = listo })
    return r.fulfill({ json: { elementos: [], total: 0 } })
  })

  await page.goto('/personal/trabajos')
  const boton = page.getByRole('button', { name: 'Actualizar' })
  const hora = page.getByText(/^Actualizado a las /)
  await expect(hora).toBeVisible()
  await expect(boton).toBeEnabled()

  lento = true
  await boton.click()
  await expect(boton).toBeDisabled()
  await expect(page.getByText('Actualizando…')).toBeVisible()
  soltar()
  await expect(boton).toBeEnabled()
  await expect(hora).toBeVisible()
})
