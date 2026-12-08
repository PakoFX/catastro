import { expect, test } from '@playwright/test'

test('la fecha y el clima de Coatzacoalcos aparecen encima de la portada', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-08T03:00:00Z'))
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.route('**/api/v1/tarifas/vigentes', (ruta) => ruta.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) =>
    ruta.fulfill({ json: { current: { temperature_2m: 27.4, weather_code: 95, is_day: 0 } } }))
  await page.goto('/')

  const fecha = page.locator('time[datetime="2026-12-07"]')
  await expect(fecha).toHaveText('lunes 7 de diciembre de 2026')
  await expect(fecha).toBeInViewport({ ratio: 1 })
  await expect(page.getByText('27 °C · Tormenta')).toBeInViewport({ ratio: 1 })
  expect(await fecha.evaluate((elemento) => {
    const portada = document.querySelector('[aria-labelledby="portada-titulo"]')
    return portada !== null && elemento.getBoundingClientRect().bottom <= portada.getBoundingClientRect().top
  })).toBe(true)
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
})
