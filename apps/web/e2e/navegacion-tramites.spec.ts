import { expect, test, type Page } from '@playwright/test'

// #1128: menos clics al iniciar un trámite y «Volver» que regresa a donde se estaba. API simulada (page.route), sin base.

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios', 'documento:subir:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const predio = {
  uuid: A, clave: '0104000010100100700001', colonia: 'Centro', calle_frente: 'Hidalgo', numero_postal: '12', estado: 'activo',
  superficie_m2: '100.00', al_corriente: true, propio: true, cedula_folio: null, cedula_vence: null,
}
async function simularApi(page: Page, { predios = [predio], tramites = [] as object[] } = {}) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: predios }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/tramites/requisitos?*', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: tramites, total: tramites.length } }))
}

test('#1128 · Mis trámites trae arriba «Iniciar un trámite» con el predio y sus trámites', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-tramites')
  const iniciar = page.getByRole('region', { name: 'Iniciar un trámite' })
  await expect(iniciar.getByRole('heading', { name: 'Predio seleccionado' })).toBeVisible()
  await expect(iniciar.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeVisible()
  await expect(iniciar.getByRole('link', { name: 'Registrar un predio nuevo' })).toBeVisible()
})

test('#1128 · sin trámites, el botón lleva a «Iniciar un trámite» en la misma página', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-tramites')
  await expect(page.getByRole('link', { name: 'Iniciar un trámite' })).toHaveCount(2)
  await page.getByRole('table').getByRole('link', { name: 'Iniciar un trámite' }).click()
  await expect(page).toHaveURL(/\/mis-tramites\?pagina=1#iniciar-tramite$/)
  await expect(page.getByRole('heading', { name: 'Iniciar un trámite' })).toBeInViewport()
})

test('#1128 · sin predios, Mis trámites dice cómo agregar uno', async ({ page }) => {
  await simularApi(page, { predios: [] })
  await page.goto('/mis-tramites')
  const iniciar = page.getByRole('region', { name: 'Iniciar un trámite' })
  await expect(iniciar).toContainText('Todavía no tienes predios en tu cuenta.')
  await expect(iniciar.getByRole('link', { name: 'Vincular con tu recibo predial' })).toBeVisible()
})

test('#1128 · el alta abierta desde Mis trámites regresa a Mis trámites, con «Volver» y con «Cancelar»', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-tramites')
  await page.getByRole('link', { name: 'Registrar un predio nuevo' }).click()
  await page.getByRole('link', { name: 'Volver a Mis trámites' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-tramites')

  await page.getByRole('region', { name: 'Iniciar un trámite' }).getByRole('link', { name: 'Cambio de propietario' }).click()
  await expect(page).toHaveURL('/mis-predios/cambio-propietario')
  await page.getByRole('button', { name: 'Cancelar' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-tramites')
})

test('#1128 · la baja abierta directo regresa a Trámites del predio, no a Mis predios', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/movimiento?tipo=baja&predio=${A}`)
  await expect(page.getByRole('link', { name: 'Volver a Trámites del predio' })).toHaveAttribute('href', `/mis-predios/tramites?predio=${A}`)
})
