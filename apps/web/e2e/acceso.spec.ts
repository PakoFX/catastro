import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

test('KAT-3: el registro cambia de persona con el teclado', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/registro')
  const fisica = page.getByRole('tab', { name: /Persona F.sica/ })
  const moral = page.getByRole('tab', { name: 'Persona Moral' })
  await expect(fisica).toHaveAttribute('aria-selected', 'true')
  await fisica.focus()
  await page.keyboard.press('ArrowRight')
  await expect(moral).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('tabpanel', { name: 'Persona Moral' })).toBeVisible()
  await page.keyboard.press('ArrowLeft')
  await expect(page.getByRole('tabpanel', { name: /Persona F.sica/ })).toBeVisible()
})

for (const [ruta, etiqueta, confirmar] of [
  ['/registro', 'Contraseña (Mínimo 12 caracteres)', 'Confirmar contraseña'],
  ['/restablecer?token=prueba', 'Contraseña nueva', 'Repite la contraseña'],
] as const) {
  test(`CES: en ${ruta} el aviso de que no coinciden se quita al corregir la contraseña`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
    await page.goto(ruta)
    const contrasena = page.getByLabel(etiqueta, { exact: true })
    const confirmacion = page.getByLabel(confirmar, { exact: true })
    await confirmacion.pressSequentially('Catastro2026!')
    await contrasena.pressSequentially('Catastro2026')
    await contrasena.blur()
    await expect(page.getByText('Las contraseñas no coinciden')).toBeVisible()
    await contrasena.press('End')
    await contrasena.pressSequentially('!')
    await expect(page.getByText('Las contraseñas no coinciden')).toHaveCount(0)
  })
}

for (const status of [422, 500]) {
  test(`KAT-3: el error ${status} de recuperacion conserva la posicion del formulario`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
    await page.route('**/api/v1/cuentas/recuperar', (ruta) => ruta.fulfill({
      status,
      contentType: 'application/problem+json',
      json: { type: 'error-prueba', title: 'No pudimos enviar el enlace', status },
    }))
    await page.goto('/recuperar')
    const identificador = page.getByLabel('Correo, CURP o RFC')
    const enviar = page.getByRole('button', { name: 'Enviar enlace' })
    await identificador.fill('ana@correo.mx')
    await sinBrincos(page, { identificador, enviar }, async () => {
      await enviar.click()
      await expect(page.getByRole('alert').filter({ hasText: 'No pudimos enviar el enlace' })).toBeVisible()
    })
  })
}

for (const ruta of ['/ingreso', '/registro', '/recuperar', '/restablecer', '/verificar-correo', '/segundo-factor']) {
  test(`KAT-3: ${ruta} es accesible en el tema del dispositivo`, async ({ page }, info) => {
    const movil = info.project.name === 'telefono'
    await page.setViewportSize({ width: movil ? 360 : 1280, height: 800 })
    await page.emulateMedia({ colorScheme: movil ? 'dark' : 'light', reducedMotion: 'reduce' })
    await page.route('**/api/v1/sesiones/actual', (peticion) => ruta === '/segundo-factor'
      ? peticion.fulfill({ json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [] } })
      : peticion.fulfill({ status: 401 }))
    await page.route('**/api/v1/cuentas/verificar-correo', (peticion) => peticion.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { status: 422, title: 'El enlace ya no es valido' },
    }))
    await page.goto(ruta + (ruta === '/verificar-correo' || ruta === '/restablecer' ? '?token=prueba' : ''))
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    const panel = page.locator('aside').filter({ hasText: 'Ventanilla digital' })
    if (movil) {
      await expect(panel).toBeHidden()
    } else {
      const formulario = page.locator('[data-slot="formulario-acceso"]')
      await expect(panel).toBeVisible()
      const izquierda = (await panel.boundingBox())!
      const derecha = (await formulario.boundingBox())!
      expect(izquierda.width / derecha.width).toBeCloseTo(1.5, 2)
      expect(izquierda.height).toBeCloseTo(derecha.height, 0)
    }
    const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
    expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
  })
}
