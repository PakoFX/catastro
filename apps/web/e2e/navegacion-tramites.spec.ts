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

test('«Iniciar un trámite» de Mis trámites lleva a Trámites del predio, y el menú marca Mis trámites', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-tramites')
  await expect(page.getByRole('heading', { name: 'Predio seleccionado' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Iniciar un trámite' })).toHaveCount(2)
  await page.getByRole('link', { name: 'Iniciar un trámite' }).first().click()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-predios/tramites')
  await expect(page.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeVisible()
  const menu = page.getByRole('navigation', { name: 'Principal' })
  await expect(menu.getByRole('link', { name: 'Mis trámites' })).toHaveAttribute('aria-current', 'page')
  await expect(menu.getByRole('link', { name: 'Mis predios' })).not.toHaveAttribute('aria-current', 'page')
  await expect(menu.getByRole('link', { name: 'Mis predios' })).not.toHaveClass(/(^|\s)active(\s|$)/)
  await page.getByRole('link', { name: 'Volver a Mis trámites' }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/mis-tramites')
})

test('Trámites del predio abierta con un trámite elegido (como desde el inicio) marca Mis trámites en el menú, no Mis predios', async ({ page }) => {
  await simularApi(page)
  await page.goto('/mis-predios/tramites?tipo=cedula')
  const menu = page.getByRole('navigation', { name: 'Principal' })
  await expect(menu.getByRole('link', { name: 'Mis trámites' })).toHaveAttribute('aria-current', 'page')
  await expect(menu.getByRole('link', { name: 'Mis predios' })).not.toHaveAttribute('aria-current', 'page')
})

test('#1128 · la baja abierta directo regresa a Trámites del predio, no a Mis predios', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/mis-predios/movimiento?tipo=baja&predio=${A}`)
  await expect(page.getByRole('link', { name: 'Volver a Trámites del predio' })).toHaveAttribute('href', `/mis-predios/tramites?predio=${A}`)
})
