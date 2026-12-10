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
      ? ruta.fulfill({ json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [] } })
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
    json: { rol: 'GES', elevada: false, segundo_factor: false, tiene_efirma: true, permisos: [] },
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
    json: { rol: 'GES', elevada: confirmado, segundo_factor: confirmado, tiene_efirma: false, permisos: [] },
  }))
  await page.route('**/api/v1/sesiones/actual/segundo-factor', (ruta) => {
    confirmado = true
    return ruta.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/sesiones/actual/totp', (ruta) => ruta.fulfill({
    status: 409,
    contentType: 'application/problem+json',
    json: { type: 'conflicto-estado', status: 409, title: 'Conflicto', detail: 'Ya tienes un segundo factor activo' },
  }))
  await page.goto('/segundo-factor')

  await page.getByRole('button', { name: 'e.firma' }).click()
  await expect(page.getByText(/Para registrar tu e.firma por primera vez/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Usar código TOTP' }).click()
  await page.getByRole('button', { name: 'Configurar app autenticadora' }).click()
  await expect(page.getByText(/Tu app autenticadora ya está configurada/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Configurar app autenticadora' })).toHaveCount(0)
  await page.getByLabel('Código', { exact: true }).fill('123456')
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Entrar con e.firma' })).toBeVisible()
  await expect(page.getByLabel('Seleccionar certificado (.cer)')).toHaveCount(1)
})

test('una operación sensible con el segundo factor vencido pide confirmarlo y regresa', async ({ page }) => {
  let verificado = false
  await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
    json: { rol: 'DIR', elevada: verificado, segundo_factor: true, tiene_efirma: false, permisos: [] },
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
    json: { rol: 'DIR', elevada: verificado, segundo_factor: verificado, tiene_efirma: false, permisos: ['predio:ver:todos'] },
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
