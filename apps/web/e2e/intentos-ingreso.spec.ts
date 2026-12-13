import { expect, test } from '@playwright/test'

// La contraseña incorrecta dice cuántos intentos quedan y, al quinto, ya no deja intentar hasta que pasan los 15 minutos
// del bloqueo. La API responde igual exista la cuenta o no (RF-CTA-10): la cuenta la lleva la pantalla. API simulada.

test('cada contraseña incorrecta baja los intentos y al quinto no deja intentar hasta que pasa el bloqueo', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-12-11T16:00:00-06:00') })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  let peticiones = 0
  await page.route('**/api/v1/sesiones', (r) => {
    peticiones++
    return r.fulfill({ status: 401, contentType: 'application/problem+json', json: { type: 'no-autenticado', status: 401, title: 'Los datos de acceso no coinciden' } })
  })
  await page.goto('/ingreso')
  const correo = page.getByLabel('Correo, CURP o RFC')
  const contrasena = page.getByLabel('Contraseña', { exact: true })
  const entrar = page.locator('form button[type=submit]')
  await correo.fill('ana@correo.mx')

  for (const quedan of ['Te quedan 4 intentos', 'Te quedan 3 intentos', 'Te quedan 2 intentos', 'Te queda 1 intento']) {
    await contrasena.fill('equivocada')
    await entrar.click()
    await expect(page.getByText(quedan)).toBeVisible()
    await expect(page.getByText('Los datos de acceso no coinciden.')).toBeVisible()
  }
  await contrasena.fill('equivocada')
  await entrar.click()
  const bloqueo = page.getByRole('alert').filter({ hasText: 'Ya no puedes intentar con esta cuenta' })
  await expect(bloqueo).toContainText('a las 4:15')
  await expect(entrar).toBeDisabled()
  await expect(entrar).toHaveText('Bloqueada · 15:00')
  await page.clock.fastForward('01:05')
  await expect(entrar).toHaveText('Bloqueada · 13:55')
  expect(peticiones).toBe(5)

  // Recargar no lo quita; otra cuenta sí puede intentar.
  await page.reload()
  await correo.fill('ana@correo.mx')
  await expect(bloqueo).toBeVisible()
  await expect(entrar).toBeDisabled()
  await correo.fill('beto@correo.mx')
  await expect(bloqueo).toHaveCount(0)
  await expect(entrar).toHaveText('Iniciar sesión')

  // Pasados los 15 minutos vuelve a dejar intentar, con los 5 intentos.
  await correo.fill('ana@correo.mx')
  await page.clock.fastForward('14:30')
  await expect(bloqueo).toHaveCount(0)
  await expect(entrar).toHaveText('Iniciar sesión')
  await expect(page.getByText(/Te quedan? \d/)).toHaveCount(0)
  await contrasena.fill('equivocada')
  await entrar.click()
  await expect(page.getByText('Te quedan 4 intentos')).toBeVisible()
})
