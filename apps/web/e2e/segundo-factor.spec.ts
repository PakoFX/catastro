import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

test('cancelar la verificación cierra la sesión pendiente y vuelve a Inicio', async ({ page }) => {
  let sesion = true
  await page.route('**/api/v1/sesiones/actual', (ruta) => {
    if (ruta.request().method() === 'DELETE') {
      sesion = false
      return ruta.fulfill({ status: 204 })
    }
    return sesion
      ? ruta.fulfill({ json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [], codigos_recuperacion: 10 } })
      : ruta.fulfill({ status: 401 })
  })
  await page.goto('/segundo-factor')
  await page.getByRole('button', { name: 'Cancelar inicio de sesión' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/')
  await expect(page.getByRole('link', { name: 'Iniciar sesión' })).toBeVisible()
  expect(sesion).toBe(false)
})

test('la verificación conserva la alineación al cambiar de método', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [], codigos_recuperacion: 10 },
  }))
  await page.goto('/segundo-factor')

  const titulo = page.getByRole('heading', { name: 'Verificación de seguridad' })
  const metodos = page.getByRole('group', { name: 'Método de verificación' })
  const codigo = metodos.getByRole('button', { name: 'Código TOTP' })
  const efirma = metodos.getByRole('button', { name: 'e.firma' })
  await expect(codigo).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByLabel('Código', { exact: true })).toBeVisible()
  expect((await codigo.boundingBox())?.width).toBeCloseTo((await efirma.boundingBox())!.width, 1)

  await sinBrincos(page, { titulo, metodos }, async () => {
    await efirma.focus()
    await page.keyboard.press('Enter')
    await expect(efirma).toHaveAttribute('aria-pressed', 'true')
    await expect(page.getByLabel('Seleccionar certificado (.cer)')).toHaveCount(1)
    await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toBeVisible()
  })
})

test('e.firma se puede seleccionar y guía el primer registro', async ({ page }) => {
  let confirmado = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: confirmado, segundo_factor: confirmado, tiene_efirma: false, permisos: [], codigos_recuperacion: 10 },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    confirmado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.goto('/segundo-factor')

  await page.getByRole('button', { name: 'e.firma' }).click()
  await expect(page.getByText(/Para registrar tu e.firma por primera vez/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Usar código TOTP' }).click()
  await expect(page.getByRole('button', { name: 'Configurar app autenticadora' })).toHaveCount(0)
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toBeVisible()
  await expect(page.getByLabel('Seleccionar certificado (.cer)')).toHaveCount(1)
})

test('una operación sensible con el segundo factor vencido pide confirmarlo y regresa', async ({ page }) => {
  let verificado = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'DIR', elevada: verificado, segundo_factor: true, tiene_efirma: false, permisos: [], codigos_recuperacion: 10 },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    verificado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.goto('/segundo-factor?volver=%2Fpersonal&motivo=reciente')

  await expect(page.getByText(/pide confirmar tu identidad si pasaron más de 30 minutos/)).toBeVisible()
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/personal')
  expect(verificado).toBe(true)
})

test('PAK-14 · segundo factor respeta `volver` con parámetros de consulta', async ({ page }) => {
  let verificado = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'DIR', elevada: verificado, segundo_factor: verificado, tiene_efirma: false, permisos: ['predio:ver:todos'], codigos_recuperacion: 10 },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    verificado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route(/\/api\/v1\/predios(?:\?|$)/, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))

  await page.goto('/segundo-factor?volver=%2Fpersonal%2Fvisor-catastral%3Fzona%3Dsuburbana%26uso%3Dcomercial')
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()

  await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL(
    (url) =>
      url.pathname === '/personal/visor-catastral'
      && url.searchParams.get('zona') === 'suburbana'
      && url.searchParams.get('uso') === 'comercial',
  )
  expect(verificado).toBe(true)
})

const CODIGOS = ['7K3M-QX9P', 'A2B3-C4D5', 'E6F7-G8H9', 'J2K3-L4M5', 'N6P7-Q8R9', 'S2T3-U4V5', 'W6X7-Y8Z9', '2345-6789', 'ABCD-EFGH', 'JKLM-NPQR']

test('#889 · RF-CTA-15 · al activar la app autenticadora se muestran los códigos de recuperación una sola vez', async ({ page }) => {
  let activa = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: activa, segundo_factor: activa, tiene_efirma: false, permisos: [], codigos_recuperacion: activa ? 10 : null },
  }))
  await page.route('**/api/v1/sesiones/actual/totp', (ruta) => {
    if (ruta.request().method() === 'POST') return ruta.fulfill({ json: { secreto: 'JBSWY3DPEHPK3PXP', uri: 'otpauth://totp/Catastro:ges', qr_png: 'iVBORw0KGgo=' } })
    activa = true
    return ruta.fulfill({ json: { codigos: CODIGOS } })
  })
  await page.goto('/segundo-factor?volver=%2Fpersonal')

  await expect(page.getByRole('heading', { name: 'Activa tu segundo factor' })).toBeVisible()
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Activar y entrar' }).click()

  await expect(page.getByRole('heading', { name: 'Códigos de recuperación', exact: true })).toBeVisible()
  const lista = page.getByRole('list', { name: 'Códigos de recuperación' })
  await expect(lista.getByRole('listitem')).toHaveCount(10)
  await expect(lista).toContainText('7K3M-QX9P')
  const descarga = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Descargar .txt' }).click()
  expect((await descarga).suggestedFilename()).toBe('codigos-recuperacion-catastro.txt')

  const continuar = page.getByRole('button', { name: 'Continuar' })
  await expect(continuar).toBeDisabled()
  await page.getByLabel('Ya los guardé en un lugar seguro').check()
  await continuar.click()
  await expect(page).toHaveURL((url) => url.pathname === '/personal')
})

test('#889 · RF-CTA-15 · sin la app se entra con un código de recuperación y se ofrece configurarla o generar otros', async ({ page }) => {
  let verificado = false
  let enviado: unknown
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'ADM', elevada: verificado, segundo_factor: verificado, tiene_efirma: false, permisos: [], codigos_recuperacion: verificado ? 1 : 2 },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    enviado = ruta.request().postDataJSON()
    verificado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/sesiones/actual/codigos-recuperacion', (ruta) => ruta.fulfill({ json: { codigos: CODIGOS } }))
  await page.goto('/segundo-factor?volver=%2Fpersonal')

  // Arriba del enlace, la pregunta de cuándo usarlo; con el código de recuperación ya no se muestra.
  const pregunta = page.getByText('¿No puedes acceder a tu app autenticadora?')
  await expect(pregunta).toBeVisible()
  await page.getByRole('button', { name: 'Usar un código de recuperación' }).click()
  await expect(pregunta).toHaveCount(0)
  const campo = page.getByLabel('Código de recuperación')
  await campo.fill('123')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByText('Escribe uno de tus códigos de recuperación, como 7K3M-QX9P')).toBeVisible()
  await campo.fill('7k3m-qx9p')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()

  await expect(page.getByText('Entraste con un código de recuperación')).toBeVisible()
  await expect(page.getByText(/Te queda 1 código\./)).toBeVisible()
  expect(enviado).toEqual({ codigo: '7k3m-qx9p' })
  await expect(page.getByRole('button', { name: 'Volver a configurar mi app autenticadora' })).toBeVisible()
  await page.getByRole('button', { name: 'Generar códigos nuevos' }).click()
  await expect(page.getByRole('list', { name: 'Códigos de recuperación' }).getByRole('listitem')).toHaveCount(10)
  await page.getByLabel('Ya los guardé en un lugar seguro').check()
  await page.getByRole('button', { name: 'Continuar' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/personal')
})

test('#889 · RF-CTA-15 · al personal sin códigos se le pide generarlos, sin obligarlo', async ({ page }) => {
  let verificado = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'DIR', elevada: verificado, segundo_factor: verificado, tiene_efirma: false, permisos: [], codigos_recuperacion: 0 },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    verificado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.goto('/segundo-factor?volver=%2Fpersonal')
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByText('Aún no tienes códigos de recuperación')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Volver a configurar mi app autenticadora' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Ahora no' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/personal')
})

test('#979 · sin app autenticadora vinculada se abre primero la vinculación, no el código', async ({ page }) => {
  let altas = 0
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: [], codigos_recuperacion: null },
  }))
  await page.route('**/api/v1/sesiones/actual/totp', (ruta) => {
    altas++
    return ruta.fulfill({ json: { secreto: 'JBSWY3DPEHPK3PXP', uri: 'otpauth://totp/Catastro:ges', qr_png: 'iVBORw0KGgo=' } })
  })
  await page.goto('/segundo-factor?volver=%2Fpersonal')

  await expect(page.getByRole('heading', { name: 'Activa tu segundo factor' })).toBeVisible()
  await expect(page.getByRole('img', { name: 'QR para configurar la app autenticadora de Catastro' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Activar y entrar' })).toBeVisible()
  await expect(page.getByText('Ingresa el código de seis dígitos de tu app autenticadora.')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Usar un código de recuperación' })).toHaveCount(0)
  expect(altas).toBe(1)
})

test('#979 · sin app autenticadora pero con e.firma, se ofrece vincularla sin pedir un código', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [], codigos_recuperacion: null },
  }))
  await page.route('**/api/v1/sesiones/actual/totp', (ruta) =>
    ruta.fulfill({ json: { secreto: 'JBSWY3DPEHPK3PXP', uri: 'otpauth://totp/Catastro:ges', qr_png: 'iVBORw0KGgo=' } }))
  await page.goto('/segundo-factor')

  await expect(page.getByText(/Aún no vinculas una app autenticadora/)).toBeVisible()
  await expect(page.getByLabel('Código', { exact: true })).toHaveCount(0)
  await page.getByRole('button', { name: 'e.firma' }).click()
  await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toBeVisible()
  await page.getByRole('button', { name: 'Código TOTP' }).click()
  await page.getByRole('button', { name: 'Vincular app autenticadora' }).click()
  await expect(page.getByRole('img', { name: 'QR para configurar la app autenticadora de Catastro' })).toBeVisible()
})

test('anotación de Kat · en pantalla ancha, la verificación no deja un hueco grande bajo el formulario', async ({ page, isMobile }) => {
  test.skip(isMobile, 'en teléfono el panel guinda no se muestra')
  await page.setViewportSize({ width: 1366, height: 768 })
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [], codigos_recuperacion: 10 },
  }))
  await page.goto('/segundo-factor')
  const tarjeta = page.locator('[data-slot="formulario-acceso"]')
  const ultimo = page.getByRole('button', { name: 'Usar un código de recuperación' })
  await expect(ultimo).toBeVisible()
  const caja = (await tarjeta.boundingBox())!
  const fin = (await ultimo.boundingBox())!
  // Antes la tarjeta se estiraba al alto mínimo del panel guinda y quedaban ~150 px vacíos.
  expect(caja.y + caja.height - (fin.y + fin.height)).toBeLessThanOrEqual(120)
})
