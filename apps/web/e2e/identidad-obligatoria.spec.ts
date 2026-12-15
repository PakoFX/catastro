import { expect, test, type Page } from '@playwright/test'

import { datosCuenta } from './datos-cuenta'

// #958, #973 · RF-CTA-16: la cuenta que no ha entregado su INE solo usa «Mi identidad» (y la verificación por QR);
// cualquier otra página la regresa a «Mi identidad». Ya entregada, navega. API simulada (page.route), sin base.

const ciudadano = {
  rol: 'CIU',
  nombre: 'Demo Ciudadano',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const sinEnviar = {
  probada: false,
  tipo_persona: 'fisica',
  estado: 'sin_enviar',
  motivo: null,
  documentos: [{ clave: 'INE', nombre: 'Identificación oficial', subido_en: null }],
  datos: datosCuenta,
}
const enRevision = { ...sinEnviar, estado: 'por_revisar', documentos: [{ ...sinEnviar.documentos[0], subido_en: '2026-12-13T10:00:00Z' }] }
const noEncontrado = { status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }
const sinSesion = { status: 401, contentType: 'application/problem+json', json: { status: 401, title: 'Inicia sesión' } }

/** `conSesion: false` empieza en el ingreso; la identidad cambia a «en revisión» al subir la INE. */
async function simular(page: Page, { conSesion = true, sesion = ciudadano as object } = {}) {
  let entro = conSesion
  let identidad: object = sinEnviar
  await page.route('**/api/v1/**', (r) => r.fulfill(noEncontrado))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => (entro ? r.fulfill({ json: sesion }) : r.fulfill(sinSesion)))
  await page.route('**/api/v1/sesiones', (r) => {
    entro = true
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: identidad }))
  await page.route('**/api/v1/cuentas/identidad/documentos', (r) => {
    identidad = enRevision
    return r.fulfill({ json: identidad })
  })
  await page.route('**/api/v1/cuentas/actual/solicitud-baja', (r) => r.fulfill({ json: { solicitud: null } }))
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
}

const aviso = (page: Page) => page.getByText('Antes de usar el portal, sube tu INE.')
const principal = (page: Page) => page.getByRole('navigation', { name: 'Principal' })

test('#958 · sin INE, al iniciar sesión llega a «Mi identidad» con el aviso de por qué', async ({ page }) => {
  await simular(page, { conSesion: false })
  await page.goto('/ingreso')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('contrasena-de-prueba')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/identidad', { timeout: 15_000 })
  await expect(aviso(page)).toBeVisible()
  // Inicio solo regresaría aquí: no hay enlace de regreso.
  await expect(page.getByRole('main').getByRole('link', { name: /^(Regresar|Inicio)$/ })).toHaveCount(0)
})

for (const ruta of ['/', '/mis-predios', '/mis-tramites', '/recibos', '/mis-consultas', '/verificar', '/ayuda', '/privacidad', '/servicios/cedula']) {
  test(`#958 · sin INE, escribir ${ruta} regresa a «Mi identidad»`, async ({ page }) => {
    await simular(page)
    await page.goto(ruta)
    await expect(page).toHaveURL((u) => u.pathname === '/identidad', { timeout: 15_000 })
    await expect(aviso(page)).toBeVisible()
  })
}

test('#973 · sin INE, solo se ven «Mi identidad» y la cuenta: sin menú, buscador, avisos, asistente ni enlaces del pie', async ({ page }) => {
  await simular(page)
  await page.goto('/identidad')
  await expect(aviso(page)).toBeVisible()
  await expect(principal(page).getByRole('link')).toHaveText(['Mi identidad'])
  await expect(page.getByRole('link', { name: /Ir al inicio/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Buscar' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^Notificaciones/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: '¿Te ayudo?' })).toHaveCount(0)
  await expect(page.getByRole('contentinfo').getByRole('link', { name: /Preguntas frecuentes|Verificar un documento|Aviso de privacidad/ })).toHaveCount(0)
  await expect(page.getByRole('banner').getByTitle('Demo Ciudadano')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cerrar sesión' })).toBeVisible()
})

test('#958 · al subir la INE ya navega, y los trámites piden esperar la validación', async ({ page }) => {
  await simular(page)
  await page.goto('/identidad')
  await page.getByRole('button', { name: 'Subir Identificación oficial' }).click()
  await page.locator('input[accept=".pdf,application/pdf"]').setInputFiles({ name: 'ine.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n% ine\n') })
  await expect(aviso(page)).toHaveCount(0)
  await expect(page.getByRole('button', { name: '¿Te ayudo?' })).toBeVisible()
  await principal(page).getByRole('link', { name: 'Mis trámites' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/mis-tramites')
  await expect(page.getByRole('heading', { name: 'Antes valida tu identidad' })).toBeVisible()
})

test('#958 · una visita sin sesión no se regresa a «Mi identidad»', async ({ page }) => {
  await simular(page, { conSesion: false })
  await page.goto('/')
  await expect(page.getByRole('link', { name: 'Iniciar sesión', exact: true }).first()).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/')
})

test('#958 · el personal no pide su identidad ni se regresa a «Mi identidad»', async ({ page }) => {
  const gestor = { ...ciudadano, rol: 'GES', nombre: 'Demo Gestor', segundo_factor: true, permisos: ['tramite:revisar:todos'] }
  await simular(page, { sesion: gestor })
  let pidio = false
  page.on('request', (r) => { if (r.url().endsWith('/api/v1/cuentas/identidad')) pidio = true })
  await page.goto('/verificar')
  await page.goto('/')
  await expect(principal(page).getByRole('link', { name: 'Inicio' })).toBeVisible({ timeout: 15_000 })
  await expect(page).toHaveURL((u) => u.pathname === '/')
  expect(pidio).toBe(false)
})
