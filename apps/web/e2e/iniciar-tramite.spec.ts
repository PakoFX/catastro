import { expect, test, type Page } from '@playwright/test'
import { sinBrincos } from './sinBrincos'

// Las fichas públicas enlazan a Mis predios y conservan el servicio al iniciar sesión.

const ciudadano = { rol: 'CIU', nombre: 'Ana Pérez', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const tarifas = {
  elementos: [
    { tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
    { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '200.00', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' },
  ],
  total: 2,
}
const sinSesion = { type: 'no-autenticado', title: 'Inicia sesión para continuar', status: 401 }

/** API simulada. `entrar()` abre la sesión (como lo haría POST /sesiones con credenciales buenas). */
async function simularApi(page: Page, { conSesion }: { conSesion: boolean }) {
  let sesion = conSesion
  await page.route('**/api/v1/sesiones/actual', (r) => {
    if (r.request().method() === 'DELETE') {
      sesion = false
      return r.fulfill({ status: 204 })
    }
    return sesion
      ? r.fulfill({ json: ciudadano })
      : r.fulfill({ status: 401, contentType: 'application/problem+json', json: sinSesion })
  })
  await page.route('**/api/v1/sesiones', (r) => {
    sesion = true
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifas }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

const misPredios = (page: Page) => page.getByRole('heading', { name: 'Mis predios', level: 1 })

/** Sin bucle: la URL se queda donde llegó (no rebota a la portada ni al ingreso). */
async function seQuedaEn(page: Page, ruta: string) {
  await expect(page).toHaveURL((u) => u.pathname === ruta)
  await page.waitForTimeout(800)
  await expect(page).toHaveURL((u) => u.pathname === ruta)
}

test('sin sesión · la ficha de cédula pide entrar y después lleva a «Mis predios»', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('link', { name: 'ver más... sobre Cédula catastral' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios?tipo=cedula')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
})

test('con sesión · la ficha de cédula va directo a «Mis predios»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'ver más... sobre Cédula catastral' })
  await expect(iniciar).toHaveAttribute('href', '/servicios/cedula')
  await iniciar.click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
})

test('con sesión · la portada ofrece «Ir a mis predios» en lugar de «Crear mi cuenta»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Ir a mis predios' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Crear mi cuenta' })).toHaveCount(0)
})

test('al iniciar sesión desde Inicio · la portada saluda con el nombre de la cuenta', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'El Catastro de Coatzacoalcos a tu alcance', level: 1 })).toBeVisible()
  await page.getByRole('link', { name: 'Iniciar sesión', exact: true }).click()
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible()
  await page.getByRole('button', { name: 'Cerrar sesión' }).click()
  await expect(page.getByRole('heading', { name: 'El Catastro de Coatzacoalcos a tu alcance', level: 1 })).toBeVisible()
})

test('con sesión · /ingreso y /registro no muestran el formulario: van a «volver» o al inicio', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/ingreso?volver=%2Fmis-predios')
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')

  await page.goto('/ingreso')
  await seQuedaEn(page, '/')
  await expect(page.getByRole('heading', { name: 'Te damos la bienvenida' })).toHaveCount(0)

  await page.goto('/registro')
  await seQuedaEn(page, '/')
  await expect(page.getByRole('heading', { name: 'Registro de Contribuyente' })).toHaveCount(0)
})

test('con sesión · «Consultar mi predio» del pie de página llega a «Mis predios»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  await page.getByRole('link', { name: 'Consultar mi predio' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
})

test('sin sesión · /ingreso y /registro siguen mostrando su formulario', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/ingreso')
  await expect(page.getByRole('heading', { name: 'Te damos la bienvenida' })).toBeVisible()
  await page.goto('/registro')
  await expect(page.getByRole('heading', { name: 'Registro de Contribuyente' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Crear mi cuenta' })).toHaveCount(0) // no hay portada aquí
})

test('cada ficha de documento lleva a «Mis predios» con su trámite', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'ver más... sobre Cédula catastral' })
  await expect(iniciar).toHaveAttribute('href', '/servicios/cedula')
  await page.getByRole('link', { name: 'ver más... sobre Constancia de no adeudo' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios' && u.searchParams.get('tipo') === 'no_adeudo')
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible()
})

test('punto 3 del profe · sin sesión, el trámite elegido sobrevive al ingreso', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('link', { name: 'ver más... sobre Constancia de no adeudo' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios?tipo=no_adeudo')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios' && u.searchParams.get('tipo') === 'no_adeudo')
})

test('KAT-13: el error de ingreso conserva la posición de los campos', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.route('**/api/v1/sesiones', (r) => r.fulfill({
    status: 500,
    contentType: 'application/problem+json',
    json: { type: 'error-interno', title: 'Error al iniciar sesión', status: 500 },
  }))
  await page.goto('/ingreso')
  const correo = page.getByLabel('Correo, CURP o RFC')
  const contrasena = page.getByLabel('Contraseña', { exact: true })
  const enviar = page.getByRole('button', { name: 'Iniciar sesión' })
  await correo.fill('ana@correo.mx')
  await contrasena.fill('contrasena-de-prueba')
  await sinBrincos(page, { correo, contrasena, enviar }, async () => {
    await enviar.click()
    await expect(page.getByRole('alert').filter({ hasText: /error|intenta/i })).toBeVisible()
  })
})
