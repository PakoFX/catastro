import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'
import { cuentaCreada, elegirIne, simularIne } from './registro-ine'

test('El correo y el celular quedan alineados con la ayuda visible', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/registro')
  const correo = page.getByLabel('Correo Electrónico')
  const celular = page.getByLabel('Celular (10 dígitos)')
  await expect(correo).toHaveAccessibleDescription('Aquí recibirás el enlace de confirmación.')
  await expect(celular).toBeVisible()
  expect((await celular.boundingBox())!.y).toBeCloseTo((await correo.boundingBox())!.y, 0)
})

test('KAT-3: el registro cambia de persona con el teclado', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({ status: 401 }))
  await page.goto('/registro')
  const fisica = page.getByRole('tab', { name: /Persona F.sica/ })
  const moral = page.getByRole('tab', { name: 'Persona Moral' })
  await expect(fisica).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByLabel('Nombre(s)', { exact: true })).toHaveAccessibleDescription('Como aparecen en tu identificación.')
  await expect(page.getByLabel('Correo Electrónico')).toHaveAccessibleDescription(/Aquí recibirás el enlace/)
  await fisica.focus()
  await page.keyboard.press('ArrowRight')
  await expect(moral).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('tabpanel', { name: 'Persona Moral' })).toBeVisible()
  await expect(page.getByLabel('Razón Social')).toHaveAccessibleDescription(/constancia del RFC de la empresa/)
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

test('RF-CTA-01 · el registro indica con una X o una marca si las contraseñas coinciden al escribir', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/registro')
  const contrasena = page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true })
  const confirmacion = page.getByLabel('Confirmar contraseña', { exact: true })
  const aviso = page.getByRole('status').filter({ hasText: /Las contraseñas/ })
  const completar = page.getByRole('button', { name: 'Completar Registro Catastral' })
  await contrasena.fill('Catastro2026!')
  await expect(aviso).toHaveCount(0)

  await sinBrincos(page, { contrasena, confirmacion, completar }, async () => {
    await confirmacion.fill('Catastro2026?')
    await expect(confirmacion).toBeFocused()
    await expect(confirmacion).toHaveAttribute('aria-invalid', 'true')
    await expect(confirmacion).toHaveAccessibleDescription('Las contraseñas no coinciden')
    await expect(aviso.locator('svg.lucide-circle-x')).toBeVisible()
  })
  await sinBrincos(page, { contrasena, confirmacion, completar }, async () => {
    await contrasena.fill('Catastro2026?')
    await expect(confirmacion).toHaveAttribute('aria-invalid', 'false')
    await expect(confirmacion).toHaveAccessibleDescription('Las contraseñas coinciden')
    await expect(aviso.locator('svg.lucide-circle-check')).toBeVisible()
  })
  await confirmacion.fill('Catastro2026!')
  await expect(confirmacion).toHaveAccessibleDescription('Las contraseñas no coinciden')
  await expect(aviso.locator('svg.lucide-circle-x')).toBeVisible()
})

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

test('RF-CTA-04 · después del registro el reenvío espera dos minutos y reinicia el cronómetro', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-12-10T12:00:00Z') })
  await page.clock.pauseAt(new Date('2026-12-10T12:00:10Z'))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.route('**/api/v1/cuentas', (r) => r.fulfill({ status: 201, json: cuentaCreada() }))
  let reenvios = 0
  await page.route('**/api/v1/cuentas/reenviar-verificacion', (r) => {
    reenvios += 1
    expect(r.request().postDataJSON()).toEqual({ correo: 'ana@correo.mx' })
    return r.fulfill({ status: 202 })
  })
  await page.goto('/registro')
  await page.getByLabel('Nombre(s)', { exact: true }).fill('Ana')
  await page.getByLabel('Primer Apellido').fill('Pérez')
  await page.getByLabel('CURP (18 car.)', { exact: true }).fill('PEGA900101MVZRRN09')
  await page.getByLabel('Correo Electrónico').fill('ana@correo.mx')
  await page.getByLabel('Celular (10 dígitos)').fill('9211234567')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true }).fill('Catastro2026!')
  await page.getByLabel('Confirmar contraseña', { exact: true }).fill('Catastro2026!')
  await elegirIne(page)
  await simularIne(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()

  const correo = page.getByLabel('Correo de tu registro')
  const enviar = page.getByRole('button', { name: 'Enviar otro enlace' })
  const reloj = page.getByRole('timer')
  const ingreso = page.getByRole('link', { name: 'Ir a iniciar sesión' })
  await expect(correo).toHaveValue('ana@correo.mx')
  await expect(reloj).toHaveText('Puedes reenviar en 02:00.')
  await expect(enviar).toBeDisabled()
  await correo.press('Enter')
  expect(reenvios).toBe(0)

  await sinBrincos(page, { correo, enviar, ingreso }, async () => {
    await page.clock.fastForward(119_000)
    await expect(reloj).toHaveText('Puedes reenviar en 00:01.')
    await expect(enviar).toBeDisabled()
    await page.clock.fastForward(1_000)
    await expect(enviar).toBeEnabled()
  })
  await sinBrincos(page, { correo, enviar, ingreso }, async () => {
    await enviar.click()
    await expect(reloj).toHaveText('Puedes reenviar en 02:00.')
    await expect(enviar).toBeDisabled()
    await expect(page.getByText('Si la cuenta está por verificar, te llegará un enlace nuevo y el anterior dejará de servir.')).toBeVisible()
  })
  expect(reenvios).toBe(1)
})

for (const [yaVerificado, titulo] of [
  [false, 'Correo verificado'],
  [true, 'Tu correo ya está confirmado'],
] as const) {
  test(`#681 · el enlace ${yaVerificado ? 'ya usado' : 'nuevo'} dice «${titulo}» y lleva a iniciar sesión`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
    let envios = 0
    await page.route('**/api/v1/cuentas/verificar-correo', (r) => {
      envios += 1
      return r.fulfill({ json: { ya_verificado: yaVerificado } })
    })
    await page.goto('/verificar-correo?token=prueba')
    await expect(page.getByRole('heading', { level: 1, name: titulo })).toBeVisible()
    await expect(page.getByText(/Inicia sesión con el correo que registraste.*«Mis predios»/)).toBeVisible()
    await expect(page.getByText('No pudimos verificar tu correo')).toHaveCount(0)
    await page.getByRole('status').getByRole('link', { name: 'Iniciar sesión' }).click()
    await expect(page).toHaveURL((url) => url.pathname === '/ingreso' && url.searchParams.get('volver') === '/mis-predios')
    expect(envios).toBe(1)
  })
}

test('#622 · /ingreso ofrece otro enlace a quien no ha confirmado su correo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.route('**/api/v1/sesiones', (r) => r.fulfill({
    status: 403, contentType: 'application/problem+json',
    json: { type: 'prohibido', title: 'No tienes permiso para esta operación', status: 403, detail: 'verifica tu correo antes de iniciar sesión' },
  }))
  await page.goto('/ingreso')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('Catastro2026!')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByText('Confirma tu correo antes de iniciar sesión.')).toBeVisible()
  await expect(page.getByLabel('Correo de tu registro')).toHaveValue('ana@correo.mx')
  await expect(page.getByRole('button', { name: 'Enviar otro enlace' })).toBeEnabled()
})

test('#623 · el registro rechaza nombres ocultos, un celular con 0 y una contraseña repetida', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/registro')
  await page.getByLabel('Nombre(s)', { exact: true }).fill('\u200B')
  await page.getByLabel('Celular (10 dígitos)').fill('0000000000')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true }).fill('aaaaaaaaaaaa')
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByText('Hay caracteres no válidos: escríbelo sin símbolos ocultos')).toBeVisible()
  await expect(page.getByText('El celular no puede empezar con 0')).toBeVisible()
  await expect(page.getByText('No uses un solo carácter repetido')).toBeVisible()
})

test('RF-CTA-04 · un reenvío fallido no inicia el cronómetro y el plazo corresponde al correo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.route('**/api/v1/cuentas/verificar-correo', (r) => r.fulfill({
    status: 422, contentType: 'application/problem+json', json: { status: 422, title: 'El enlace ya no es válido' },
  }))
  let intentos = 0
  await page.route('**/api/v1/cuentas/reenviar-verificacion', (r) => {
    intentos += 1
    return intentos === 1
      ? r.fulfill({ status: 500, contentType: 'application/problem+json', json: { status: 500, title: 'No se pudo enviar' } })
      : r.fulfill({ status: 202 })
  })
  await page.goto('/verificar-correo?token=prueba')
  const correo = page.getByLabel('Correo de tu registro')
  const enviar = page.getByRole('button', { name: 'Enviar otro enlace' })
  const reloj = page.getByRole('timer')
  await correo.fill('ana@correo.mx')
  await enviar.click()
  await expect(page.getByText('No se pudo enviar. Intenta de nuevo.', { exact: true })).toBeVisible()
  await expect(reloj).toBeEmpty()
  await expect(enviar).toBeEnabled()
  await enviar.click()
  await expect(reloj).toHaveText(/Puedes reenviar en \d{2}:\d{2}\./)
  await expect(enviar).toBeDisabled()
  await correo.fill('otro@correo.mx')
  await expect(enviar).toBeEnabled()
  await expect(reloj).toBeEmpty()
  await correo.fill('ANA@correo.mx')
  await expect(reloj).toHaveText(/Puedes reenviar en \d{2}:\d{2}\./)
  await expect(enviar).toBeDisabled()
  expect(intentos).toBe(2)
})

for (const ruta of ['/ingreso', '/registro', '/recuperar', '/restablecer', '/verificar-correo', '/segundo-factor']) {
  test(`KAT-3: ${ruta} es accesible en el tema del dispositivo`, async ({ page }, info) => {
    const movil = info.project.name === 'telefono'
    await page.setViewportSize({ width: movil ? 360 : 1280, height: 800 })
    await page.emulateMedia({ colorScheme: movil ? 'dark' : 'light', reducedMotion: 'reduce' })
    await page.route('**/api/v1/sesiones/actual', (peticion) => ruta === '/segundo-factor'
      ? peticion.fulfill({ json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [], codigos_recuperacion: 10 } })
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
      expect(izquierda.width / derecha.width).toBeCloseTo(2 / 3, 2)
      expect(izquierda.height).toBeCloseTo(derecha.height, 0)
    }
    const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
    expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
  })
}
