import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

for (const ruta of ['/privacidad', '/terminos', '/accesibilidad']) {
  test(`KAT-4: ${ruta} cabe a 360 px con el texto al 125 %`, async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 800 })
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({ status: 401 }))
    await page.goto(ruta)
    const agrandar = page.getByRole('button', { name: 'Agrandar texto' })
    await agrandar.click()
    await agrandar.click()
    await expect(agrandar).toBeDisabled()
    const comprobarAncho = async () => {
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360)
    }

    await comprobarAncho()
    if (ruta === '/privacidad') {
      for (const pestaña of await page.getByRole('tab').all()) {
        await pestaña.click()
        await expect(pestaña).toHaveAttribute('aria-selected', 'true')
        await expect(page.getByRole('tabpanel')).toBeVisible()
        await comprobarAncho()
      }
    }
    const resultado = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
    expect(resultado.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
  })
}
