import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

test('KAT-368 · la Ayuda y el aviso de privacidad piden representación notariada', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({ status: 401 }))
  const requisito = 'Instrumento público o carta poder notariada, si el predio es de otra persona.'
  // #636: en las fichas y la Ayuda, la representación sale del catálogo, como el resto de los documentos.
  await page.route('**/api/v1/tramites/requisitos?*', (peticion) =>
    peticion.fulfill({ json: [{ nombre: 'Instrumento público o carta poder notariada', obligatorio: false, condicion: 'Solo si el predio es de otra persona', para: 'moral' }] }))
  const delCatalogo = 'Instrumento público o carta poder notariada, para personas morales (opcional).'

  await page.goto('/servicios/cedula')
  await expect(page.getByText(delCatalogo, { exact: true })).toBeVisible()

  await page.goto('/servicios/no_adeudo')
  await expect(page.getByText(delCatalogo, { exact: true })).toBeVisible()

  await page.goto('/ayuda')
  await page.getByText('¿Cuáles son los requisitos para solicitar la cédula catastral?').click()
  await expect(page.getByText(delCatalogo, { exact: true })).toBeVisible()

  await page.goto('/privacidad')
  await page.getByRole('tab', { name: 'Cédulas Catastrales' }).click()
  await expect(page.getByRole('tabpanel').getByText(requisito, { exact: true })).toHaveCount(1) // #989: solo personas morales
  await page.getByRole('tab', { name: 'Constancias' }).click()
  await expect(page.getByRole('tabpanel').getByText(requisito, { exact: true })).toHaveCount(1) // #989: solo personas morales
})

for (const ruta of ['/privacidad', '/terminos', '/accesibilidad']) {
  test(`KAT-4: ${ruta} cabe a 360 px con el texto al 125 %`, async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 800 })
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({ status: 401 }))
    await page.goto(ruta)
    await page.getByRole('button', { name: 'Accesibilidad', exact: true }).click()
    const agrandar = page.getByRole('button', { name: 'Agrandar texto' })
    await agrandar.click()
    await agrandar.click()
    await expect(agrandar).toBeDisabled()
    await page.keyboard.press('Escape')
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
