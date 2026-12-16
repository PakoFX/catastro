import { expect, test, type Page } from '@playwright/test'
import { sinBrincos } from './sinBrincos'

// Las fichas públicas enlazan a Trámites del predio y conservan el servicio al iniciar sesión.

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
async function simularApi(page: Page, { conSesion, cuenta = ciudadano }: { conSesion: boolean; cuenta?: object }) {
  let sesion = conSesion
  await page.route('**/api/v1/sesiones/actual', (r) => {
    if (r.request().method() === 'DELETE') {
      sesion = false
      return r.fulfill({ status: 204 })
    }
    return sesion
      ? r.fulfill({ json: cuenta })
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
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

const misPredios = (page: Page) => page.getByRole('heading', { name: 'Mis predios', level: 1 })
const tramitesDelPredio = (page: Page) => page.getByRole('heading', { name: 'Trámites del predio', level: 1 })

/** Sin bucle: la URL se queda donde llegó (no rebota a la portada ni al ingreso). */
async function seQuedaEn(page: Page, ruta: string) {
  await expect(page).toHaveURL((u) => u.pathname === ruta)
  await page.waitForTimeout(800)
  await expect(page).toHaveURL((u) => u.pathname === ruta)
}

test('sin sesión · la ficha de cédula pide entrar y después lleva a «Trámites del predio»', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('link', { name: 'Ver más sobre Cédula catastral' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios/tramites?tipo=cedula')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(tramitesDelPredio(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios/tramites')
})

test('con sesión · la ficha de cédula va directo a «Trámites del predio»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Ver más sobre Cédula catastral' })
  await expect(iniciar).toHaveAttribute('href', '/servicios/cedula')
  await iniciar.click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(tramitesDelPredio(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios/tramites')
})

test('#1126 · con sesión, la portada no repite botones: ni «Ir a mis predios» ni «Crear mi cuenta»', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Ir a mis predios' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Explorar trámites' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Crear mi cuenta', exact: true })).toHaveCount(0)
})

test('#972 · el botón de crear cuenta abre la elección de persona y lleva al formulario correcto', async ({ page }, info) => {
  await page.setViewportSize({ width: info.project.name === 'telefono' ? 390 : 1280, height: 780 })
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  const panel = page.getByRole('dialog', { name: '¿Para quién es la cuenta?' })
  const crear = page.getByRole('button', { name: 'Crear mi cuenta', exact: true })
  await crear.press('Enter')
  await expect(panel).toBeVisible()
  await expect(panel).not.toHaveAttribute('aria-modal', 'true')
  await expect(crear).toBeVisible()
  await panel.getByRole('link', { name: /Persona moral/ }).click()
  await expect(page).toHaveURL('/registro?tipo=moral')
  await expect(page.getByRole('tab', { name: /Persona Moral/ })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByLabel('Razón Social')).toBeVisible()
  await expect(panel).toHaveCount(0)

  await page.goto('/ingreso')
  await page.getByRole('button', { name: 'Crear cuenta', exact: true }).click()
  await panel.getByRole('link', { name: /Persona física/ }).click()
  await expect(page).toHaveURL('/registro?tipo=fisica')
  await expect(page.getByRole('tab', { name: /Persona Física/ })).toHaveAttribute('aria-selected', 'true')
})

test('al iniciar sesión desde Inicio · se queda en la portada y saluda con el nombre de la cuenta', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'El Catastro de Coatzacoalcos a tu alcance', level: 1 })).toBeVisible()
  await page.getByRole('link', { name: 'Iniciar sesión', exact: true }).click()
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/')
  const encabezado = page.getByRole('banner')
  await expect(encabezado.getByText('Ana Pérez', { exact: true })).toBeVisible()
  await encabezado.getByRole('button', { name: 'Cerrar sesión' }).click()
  await expect(page.getByRole('heading', { name: 'El Catastro de Coatzacoalcos a tu alcance', level: 1 })).toBeVisible()
})

test('con sesión · /ingreso y /registro no muestran el formulario: van a «volver» o a la portada', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/ingreso?volver=%2F')
  await seQuedaEn(page, '/')
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible()

  await page.goto('/ingreso?volver=%2Fmis-predios')
  await expect(misPredios(page)).toBeVisible({ timeout: 15_000 })
  await seQuedaEn(page, '/mis-predios')
  await expect(page.getByRole('heading', { name: 'Te damos la bienvenida' })).toHaveCount(0)

  await page.goto('/registro')
  await expect(page.getByRole('heading', { name: 'BIENVENIDO, Ana Pérez', level: 1 })).toBeVisible({ timeout: 15_000 })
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
  await expect(page.getByRole('button', { name: 'Crear mi cuenta', exact: true })).toHaveCount(0)
})

test('cada ficha de documento lleva a «Trámites del predio» con su trámite', async ({ page }) => {
  await simularApi(page, { conSesion: true })
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Ver más sobre Cédula catastral' })
  await expect(iniciar).toHaveAttribute('href', '/servicios/cedula')
  await page.getByRole('link', { name: 'Ver más sobre Constancia de no adeudo' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(tramitesDelPredio(page)).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios/tramites' && u.searchParams.get('tipo') === 'no_adeudo')
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible()
})

test('punto 3 del profe · sin sesión, el trámite elegido sobrevive al ingreso', async ({ page }) => {
  await simularApi(page, { conSesion: false })
  await page.goto('/')
  await page.getByRole('link', { name: 'Ver más sobre Constancia de no adeudo' }).click()
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/mis-predios/tramites?tipo=no_adeudo')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Servicio elegido: Constancia de no adeudo' })).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios/tramites' && u.searchParams.get('tipo') === 'no_adeudo')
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

for (const [rol, nombre, permisos] of [
  ['CIU', 'Ana Pérez', ['predio:ver:propios', 'tramite:solicitar:propios']],
  ['MOR', 'Notaría 4', ['predio:ver:propios', 'predio:ver:instrumento', 'tramite:solicitar:propios']],
] as const) {
  test(`${rol} tras iniciar sesión sin volver se queda en la portada`, async ({ page }) => {
    await simularApi(page, {
      conSesion: false,
      cuenta: { rol, nombre, elevada: false, segundo_factor: false, tiene_efirma: false, permisos: [...permisos] },
    })
    await page.goto('/ingreso')
    await page.getByLabel('Correo, CURP o RFC').fill('cuenta@correo.mx')
    await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
    await page.getByRole('button', { name: 'Iniciar sesión' }).click()
    await expect(page.getByRole('heading', { name: `BIENVENIDO, ${nombre}`, level: 1 })).toBeVisible({ timeout: 15_000 })
    await seQuedaEn(page, '/')
  })
}

for (const [rol, nombre] of [
  ['GES', 'Gema Gestora'],
  ['DIR', 'Luis García'],
  ['ADM', 'María Flores'],
] as const) {
  test(`PAK-14 · ${rol} completa el segundo factor y llega a «/personal»`, async ({ page }) => {
    let autenticado = false
    let segundoFactor = false
    await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))
    await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
    await page.route('**/api/v1/sesiones', (r) => {
      autenticado = true
      return r.fulfill({ status: 204 })
    })
    await page.route('**/api/v1/sesiones/actual', (r) =>
      autenticado
        ? r.fulfill({ json: { rol, nombre, elevada: segundoFactor, segundo_factor: segundoFactor, tiene_efirma: false, permisos: [], codigos_recuperacion: 10 } })
        : r.fulfill({ status: 401, contentType: 'application/problem+json', json: sinSesion }),
    )
    await page.route('**/api/v1/sesiones/actual/segundo-factor', (r) => {
      segundoFactor = true
      return r.fulfill({ status: 204 })
    })

    await page.goto(rol === 'DIR' ? '/mis-predios?tipo=cedula' : '/ingreso')
    if (rol === 'DIR') await expect(page).toHaveURL((u) => u.searchParams.get('volver') === '/mis-predios?tipo=cedula')
    await page.getByLabel('Correo, CURP o RFC').fill('personal@coatzacoalcos.gob.mx')
    await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
    await page.getByRole('button', { name: 'Iniciar sesión' }).click()
    await expect(page).toHaveURL((u) => u.pathname === '/segundo-factor')
    await page.getByLabel('Código', { exact: true }).fill('123456')
    await page.getByRole('button', { name: 'Verificar', exact: true }).click()
    await expect(page.getByRole('heading', { name: `Bienvenido, ${nombre}`, level: 1 })).toBeVisible({ timeout: 15_000 })
    await seQuedaEn(page, '/personal')
  })
}
