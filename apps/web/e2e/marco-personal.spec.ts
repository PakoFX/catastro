import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

const permisosPorRol = {
  GES: ['tramite:ver:todos', 'documento:revisar:todos'],
  DIR: ['tramite:ver:todos', 'cedula:firmar:todos'],
  ADM: ['usuario:administrar:todos'],
}

for (const rol of ['GES', 'DIR', 'ADM'] as const) {
  test(`KAT-8: ${rol} tiene foco, tema y una sola seccion seleccionada`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
      json: { rol, nombre: 'Personal demo', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: permisosPorRol[rol] },
    }))
    await page.route('**/api/v1/panel/resumen', (peticion) => peticion.fulfill({ json: {} }))
    await page.route('**/api/v1/tramites?**', (peticion) => peticion.fulfill({ json: { elementos: [], total: 0 } }))
    await page.addInitScript(() => localStorage.setItem('catastro.preferencias', JSON.stringify({ tema: 'claro', texto: 'normal' })))
    await page.goto('/personal')
    const menu = page.getByRole('navigation', { name: 'Secciones' })
    await expect(menu.locator('[aria-current="page"]')).toHaveText('Inicio')
    // Con sus dos accesos autorizados, el menú de este Administrador cabe también en el teléfono.
    const desbordaEnTelefono = rol !== 'ADM' && test.info().project.name === 'telefono'
    await expect.poll(() => menu.evaluate((nodo) => ({
      horizontal: nodo.scrollWidth > nodo.clientWidth,
      vertical: nodo.scrollHeight > nodo.clientHeight,
    }))).toEqual({ horizontal: desbordaEnTelefono, vertical: false })
    const fondoClaro = await menu.evaluate((nodo) => getComputedStyle(nodo).backgroundColor)
    await page.getByRole('button', { name: 'Accesibilidad', exact: true }).click()
    await page.getByRole('button', { name: 'Tema oscuro' }).click()
    await expect(page.locator('html')).toHaveClass(/dark/)
    await expect(menu).not.toHaveCSS('background-color', fondoClaro)
    await page.getByRole('button', { name: 'Agrandar texto' }).click()
    await expect(page.locator('html')).toHaveCSS('font-size', '18px')
    await page.keyboard.press('Escape')
    await expect(page.getByRole('button', { name: 'Accesibilidad', exact: true })).toBeFocused()

    await menu.focus()
    for (const enlace of await menu.getByRole('link').all()) {
      await page.keyboard.press('Tab')
      await expect(enlace).toBeFocused()
      await expect(enlace).toHaveCSS('outline-width', '2px')
    }

    if (rol === 'ADM') return
    const bandeja = menu.getByRole('link', { name: /Bandeja de tr.mites/ })
    const filtro = menu.getByRole('link', { name: rol === 'DIR' ? /Firma de c.dulas/ : /Revisi.n de documentos/ })
    await filtro.click()
    await expect(menu.locator('[aria-current="page"]')).toHaveCount(1)
    await expect(filtro).toHaveAttribute('aria-current', 'page')
    await bandeja.click()
    await expect(menu.locator('[aria-current="page"]')).toHaveCount(1)
    await expect(bandeja).toHaveAttribute('aria-current', 'page')
  })
}

test('#323, #686, #982 · Ayuda y Accesibilidad flotan en el backoffice', async ({ page }, testInfo) => {
  await page.setViewportSize({ width: testInfo.project.name === 'telefono' ? 360 : 1280, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
    json: { rol: 'ADM', nombre: 'Personal demo', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: permisosPorRol.ADM },
  }))
  await page.route('**/api/v1/panel/resumen', (peticion) => peticion.fulfill({ json: {} }))
  await page.goto('/personal')
  const barra = page.getByRole('banner')
  const ayuda = page.getByRole('link', { name: 'Ayuda', exact: true })
  const acceso = page.getByRole('button', { name: 'Accesibilidad', exact: true })
  await expect(barra.getByRole('link', { name: 'Ayuda', exact: true })).toHaveCount(0)
  await expect(barra.getByRole('button', { name: /Accesibilidad|Agrandar texto|Tema oscuro/ })).toHaveCount(0)
  await expect(ayuda).toHaveAttribute('href', '/personal/ayuda')
  const flotantes = ayuda.locator('..')
  await expect(flotantes).toHaveCSS('position', 'fixed')
  const margen = page.viewportSize()!.width >= 640 ? '24px' : '16px'
  await expect(flotantes).toHaveCSS('right', margen)
  await expect(flotantes).toHaveCSS('bottom', margen)
  // #1075: Accesibilidad va justo arriba de Ayuda.
  const caja = (await acceso.boundingBox())!
  expect(caja.y + caja.height).toBeLessThanOrEqual((await ayuda.boundingBox())!.y)
  await acceso.click()
  const opciones = page.getByRole('dialog', { name: 'Accesibilidad' })
  await opciones.getByRole('button', { name: 'Agrandar texto' }).click()
  await expect(page.locator('html')).toHaveCSS('font-size', '18px')
  const { violations } = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
  await page.keyboard.press('Escape')
  await expect(acceso).toBeFocused()
  // Con Tab, como quien usa el teclado. El enfoque se ve con el anillo del botón (`focus-visible:ring`, una sombra),
  // que crece con `transition-all`: medir el ancho del borde a veces leía la mitad de la animación y fallaba sola.
  const sombra = () => ayuda.evaluate((el) => getComputedStyle(el).boxShadow)
  const sinFoco = await sombra()
  await page.keyboard.press('Tab')
  await expect(ayuda).toBeFocused()
  expect(await ayuda.evaluate((el) => el.matches(':focus-visible'))).toBe(true)
  // Con foco se suma el anillo a la sombra que ya tiene el botón.
  await expect.poll(sombra).not.toBe(sinFoco)
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL((url) => url.pathname === '/personal/ayuda')
  await expect(acceso).toBeVisible()
  await expect(ayuda).toHaveCount(0)
  await page.reload({ waitUntil: 'domcontentloaded' })
  await expect(page.locator('html')).toHaveCSS('font-size', '18px')
})
