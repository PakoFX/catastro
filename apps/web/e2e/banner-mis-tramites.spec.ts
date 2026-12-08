import { expect, test } from '@playwright/test'

test('Mis trámites muestra el logotipo encima de la foto del faro', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios'] },
  }))
  await page.route('**/api/v1/tramites/mios?**', (ruta) => ruta.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto('/mis-tramites')

  const logotipo = page.getByRole('img', { name: 'Gobierno de la Ciudad de Coatzacoalcos 2026–2029' })
  const faro = page.locator('img[src*="banner-tramites-faro"]')
  await expect(logotipo).toBeVisible()
  await expect(logotipo).toHaveJSProperty('naturalWidth', 4082)
  await expect(faro).toHaveJSProperty('naturalWidth', 2048)
  expect(await faro.evaluate((imagen) => {
    const tabla = document.querySelector('table')
    return tabla !== null && imagen.getBoundingClientRect().bottom <= tabla.getBoundingClientRect().top
  })).toBe(true)
  await logotipo.scrollIntoViewIfNeeded()
  expect(await logotipo.evaluate((imagen) => {
    const { x, y, width, height } = imagen.getBoundingClientRect()
    return document.elementFromPoint(x + width / 2, y + height / 2) === imagen
  })).toBe(true)
  await expect(page.getByText('Aún no has solicitado trámites.')).toBeVisible()
})
