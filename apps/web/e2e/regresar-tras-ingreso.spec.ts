import { expect, test, type Page } from '@playwright/test'

// #1132: si el ciudadano tuvo que iniciar sesión a mitad del camino, el ingreso ocupa el lugar de la página que lo
// pidió: «Regresar» vuelve a la página de antes y no al formulario de ingreso. API simulada (page.route), sin base.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const sinSesion = { type: 'no-autenticado', title: 'Inicia sesión para continuar', status: 401 }
const predio = {
  uuid: '01a1d405-582f-7a5c-aa4b-0cc1dec0070a',
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
}

async function simularApi(page: Page) {
  let sesion = false
  await page.route('**/api/v1/sesiones/actual', (r) => sesion
    ? r.fulfill({ json: ciudadano })
    : r.fulfill({ status: 401, contentType: 'application/problem+json', json: sinSesion }))
  await page.route('**/api/v1/sesiones', (r) => {
    sesion = true
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/tramites/requisitos?*', (r) => r.fulfill({ json: [] }))
}

async function entrar(page: Page) {
  await expect(page).toHaveURL((url) => url.pathname === '/ingreso')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
}

test('#1132 · tras iniciar sesión, el regreso de Trámites del predio vuelve al inicio y no al ingreso', async ({ page }) => {
  await simularApi(page)
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Iniciar trámite de Cédula catastral' })
  await iniciar.scrollIntoViewIfNeeded()
  await iniciar.click()
  await entrar(page)
  await expect(page.getByRole('heading', { name: 'Trámites del predio', level: 1 })).toBeVisible({ timeout: 15_000 })

  await page.locator('#contenido').getByRole('link', { name: /^(Volver|Regresar)/ }).first().click()
  await expect(page).toHaveURL((url) => url.pathname === '/')
  await expect(page.getByRole('heading', { name: 'Trámites en línea', level: 2 })).toBeVisible()
})

test('#1132 · tras iniciar sesión, «Atrás» del navegador no regresa al formulario de ingreso', async ({ page }) => {
  await simularApi(page)
  await page.goto('/')
  const iniciar = page.getByRole('link', { name: 'Iniciar trámite de Cédula catastral' })
  await iniciar.scrollIntoViewIfNeeded()
  await iniciar.click()
  await entrar(page)
  await expect(page.getByRole('heading', { name: 'Trámites del predio', level: 1 })).toBeVisible({ timeout: 15_000 })

  await page.goBack()
  await expect(page).toHaveURL((url) => url.pathname === '/')
})
