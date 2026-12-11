import { expect, test } from '@playwright/test'

// #648: un id que no es entero positivo en la URL es una página que no existe: 404 dentro del backoffice (con su menú),
// no «Algo salió mal» (500) en el marco público ni `PathParamError` en la consola.
const RUTAS = [
  '/personal/ordenes/abc', '/personal/ordenes/-1', '/personal/ordenes/0', '/personal/ordenes/1.5',
  '/personal/usuarios/abc', '/personal/usuarios/-1',
  // Una ruta que no existe del backoffice también se queda en su marco.
  '/personal/no-existe',
]

for (const ruta of RUTAS) {
  test(`#648 · ${ruta} muestra 404 dentro del backoffice`, async ({ page }) => {
    const errores: string[] = []
    page.on('console', (m) => { if (m.type() === 'error' && m.text().includes('PathParamError')) errores.push(m.text()) })
    page.on('pageerror', (e) => { if (e.message.includes('PathParamError')) errores.push(e.message) })
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
      json: {
        rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false,
        permisos: ['usuario:administrar:todos', 'tramite:ver:todos', 'predio:ver:todos'],
      },
    }))
    await page.goto(ruta)
    await expect(page.getByRole('heading', { name: 'No encontramos esta página', level: 1 })).toBeVisible()
    await expect(page.getByText('Error 404', { exact: true })).toBeVisible()
    await expect(page.getByText('Algo salió mal de nuestro lado')).toHaveCount(0)
    // El menú del personal sigue ahí: la página se ve en el backoffice.
    await expect(page.getByRole('navigation', { name: 'Secciones' })).toBeVisible()
    expect(errores).toEqual([])
  })
}

// Un id válido sigue abriendo la pantalla.
test('#648 · un id válido abre la ficha del usuario', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] },
  }))
  const pedido = page.waitForRequest('**/api/v1/usuarios/7')
  await page.goto('/personal/usuarios/7')
  await pedido
  await expect(page.getByRole('heading', { name: 'No encontramos esta página' })).toHaveCount(0)
  expect(new URL(page.url()).pathname).toBe('/personal/usuarios/7')
})
