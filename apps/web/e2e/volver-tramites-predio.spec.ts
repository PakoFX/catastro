import { expect, test, type Page } from '@playwright/test'

// #1046: «Volver» en Trámites del predio regresa a la página de la que se llegó y dice cuál; abierta directo,
// va a Mis predios. API simulada (page.route), sin base.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const predio = {
  uuid: A,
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
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/tramites/requisitos?*', (r) => r.fulfill({ json: [] }))
}

const titulo = (page: Page) => page.getByRole('heading', { name: 'Trámites del predio', level: 1 })

test('#1046 · desde la información del trámite, «Volver» regresa a ella y lo dice', async ({ page }) => {
  await simularApi(page)
  await page.goto('/servicios/cedula')
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  await expect(titulo(page)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Volver a Mis predios' })).toHaveCount(0)

  await page.getByRole('link', { name: 'Volver a la información del trámite' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/servicios/cedula')
})

test('#1046 · abierta directo, «Volver a Mis predios» lleva a Mis predios con el predio', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/tramites?predio=${A}`)
  await expect(titulo(page)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Volver a Mis predios' })).toHaveAttribute('href', `/mis-predios?predio=${A}`)
})

test('#1059 · el predio y el servicio elegido van en un bloque, y los trámites son filas de una sola tarjeta', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/tramites?predio=${A}&tipo=cedula`)
  await expect(titulo(page)).toBeVisible()
  const resumen = page.getByRole('region', { name: 'Predio seleccionado', exact: true })
  await expect(resumen.getByRole('status')).toContainText('Servicio elegido: Cédula catastral')
  await expect(resumen.getByRole('link', { name: 'Ver todos los trámites' })).toBeVisible()

  await resumen.getByRole('link', { name: 'Ver todos los trámites' }).click()
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('heading', { level: 3 })).toHaveCount(6)
  // Una sola tarjeta: ningún trámite trae su propia caja con borde.
  await expect(acciones.getByRole('article')).toHaveCount(0)
  expect(await acciones.locator('li').evaluateAll((filas) => filas.filter((f) => getComputedStyle(f).borderTopLeftRadius !== '0px').length)).toBe(0)
})

test('Subdividir · «Volver» regresa a Trámites del predio y lo dice', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/tramites?predio=${A}`)
  await expect(titulo(page)).toBeVisible()
  await page.getByRole('link', { name: 'Subdividir', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Subdividir el predio', level: 1 })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Volver a Mis predios' })).toHaveCount(0)

  await page.getByRole('link', { name: 'Volver a Trámites del predio' }).click()
  await expect(titulo(page)).toBeVisible()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-predios/tramites' && url.searchParams.get('predio') === A)
})

test('#1130 · desde la ficha del trámite, la subdivisión se confirma una sola vez y un doble clic pide un solo trámite', async ({ page }) => {
  await simularApi(page)
  let solicitudes = 0
  let responder = () => {}
  const respuesta = new Promise<void>((listo) => { responder = listo })
  await page.route('**/api/v1/tramites/movimiento', async (r) => {
    solicitudes += 1
    await respuesta
    await r.fulfill({ status: 409, contentType: 'application/problem+json', json: { type: 'x', status: 409, title: 'Conflicto', detail: 'Uno de los predios ya está en el trámite CAT-2026-000044' } })
  })
  await page.goto('/servicios/subdivision')
  await expect(page.getByText('Presiona «Subdividir».')).toHaveCount(0)
  await page.getByRole('link', { name: 'Solicitar trámite' }).click()
  // Con un solo predio llega directo a la pantalla que confirma; no pasa por la lista de trámites.
  await expect(page).toHaveURL((u) => u.pathname === '/mis-predios/movimiento' && u.searchParams.get('predio') === A)
  const enviar = page.getByRole('button', { name: 'Solicitar subdivisión' })
  await enviar.dblclick()
  await expect(enviar).toBeDisabled()
  await page.waitForTimeout(300)
  await expect(enviar).toBeDisabled()
  expect(solicitudes).toBe(1)
  responder()
  await expect(page.getByText('Uno de los predios ya está en el trámite CAT-2026-000044')).toBeVisible()
  expect(solicitudes).toBe(1)

  // «Atrás» vuelve a la ficha, no a una página que reenvía otra vez aquí.
  await page.goBack()
  await expect(page).toHaveURL((u) => u.pathname === '/servicios/subdivision')
})

test('Subdividir · abierta directo, «Volver a Trámites del predio» lleva a los trámites de ese predio', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/movimiento?tipo=subdivision&predio=${A}`)
  await expect(page.getByRole('heading', { name: 'Subdividir el predio', level: 1 })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Volver a Trámites del predio' }))
    .toHaveAttribute('href', `/mis-predios/tramites?predio=${A}`)
})

test('#1132 · desde los trámites del inicio, «Volver a los trámites» regresa a esa sección', async ({ page }) => {
  await simularApi(page)
  await page.goto('/')
  await page.getByRole('link', { name: 'Iniciar trámite de Cédula catastral' }).click()
  await expect(titulo(page)).toBeVisible()
  await page.getByRole('link', { name: 'Volver a los trámites' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/')
  await expect(page.getByRole('heading', { name: 'Trámites en línea' })).toBeInViewport()
})

test('#1132 · abierta directo con un trámite elegido, regresa a los trámites del inicio', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/tramites?predio=${A}&tipo=cedula`)
  await expect(page.getByRole('link', { name: 'Volver a los trámites' })).toHaveAttribute('href', '/#tramites')
})

test('#1132 · desde el catálogo de trámites, el regreso dice a dónde vuelve', async ({ page }) => {
  await simularApi(page)
  await page.goto('/tramites')
  await page.getByRole('link', { name: 'Iniciar trámite de Cédula catastral' }).click()
  await page.getByRole('link', { name: 'Volver a los trámites' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/tramites')
})
