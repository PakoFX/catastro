import { expect, test, type Page } from '@playwright/test'

// «Iniciar trámite» de la portada era un enlace fijo a /ingreso: con sesión abierta mandaba al login otra vez, y al
// entrar desde ahí (sin «volver») regresaba a la portada. Ahora va a «Mis predios», e /ingreso y /registro no
// muestran el formulario si ya hay sesión. API simulada (page.route).

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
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
  await page.route('**/api/v1/sesiones/actual', (r) =>
    sesion
      ? r.fulfill({ json: ciudadano })
      : r.fulfill({ status: 401, contentType: 'application/problem+json', json: sinSesion }),
  )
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

test('sin sesión · «Iniciar trámite» pide entrar y después lleva a «Mis predios», no a la portada', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('link', { name: 'Iniciar trámite' }).first().click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios?tipo=cedula')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
})

test('con sesión · «Iniciar trámite» va directo a «Mis predios» sin pasar por el ingreso', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Iniciar trámite' }).first()
  await expect(iniciar).toHaveAttribute('href', '/mis-predios?tipo=cedula')
  await iniciar.click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
})

test('con sesión · la portada ofrece «Ir a mis predios» en lugar de «Crear mi cuenta»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  await expect(page.getByRole('link', { name: 'Ir a mis predios' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Crear mi cuenta' })).toHaveCount(0)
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

test('punto 3 del profe · la selección lleva a «Mis predios» con su trámite elegido', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Iniciar trámite de cédula catastral' })
  await expect(iniciar).toHaveAttribute('href', '/mis-predios?tipo=cedula')
  await page.getByRole('radio', { name: 'Seleccionar Constancia de no adeudo' }).check()
  await page.getByRole('link', { name: 'Iniciar trámite de constancia de no adeudo' }).click()
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios' && u.searchParams.get('tipo') === 'no_adeudo')
  await expect(page.getByRole('status').filter({ hasText: 'Vas a solicitar la constancia de no adeudo' })).toBeVisible()
})

test('punto 3 del profe · sin sesión, el trámite elegido sobrevive al ingreso', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('radio', { name: 'Seleccionar Constancia de no adeudo' }).check()
  await page.getByRole('link', { name: 'Iniciar trámite de constancia de no adeudo' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios?tipo=no_adeudo')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Vas a solicitar la constancia de no adeudo' })).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios' && u.searchParams.get('tipo') === 'no_adeudo')
})
