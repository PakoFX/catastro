import { expect, test, type Page } from '@playwright/test'

// KAT-28 (#488): bajo el título del trámite van la dirección y la clave del predio. Un alta todavía no tiene clave
// (y a veces tampoco dirección): el renglón no deja un «·» ni un «—» sueltos. API simulada, sin base.
const FOLIO = 'CAT-2026-000488'

const detalle = (tipo: string, direccion: string, clave: string | null) => ({
  folio: FOLIO,
  tipo,
  estado: 'recibido',
  fecha_solicitud: '2026-12-10T09:00:00Z',
  fecha_limite: '2027-01-04',
  titular: 'DEMO CIU',
  clave,
  direccion,
  eventos: [{ de: null, a: 'recibido', creado_en: '2026-12-10T09:00:00Z', motivo: null, quien: 'Solicitante' }],
  requisitos: [],
})
const caso = { asignado: null, mio: false, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null, causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] }

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] }
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos'] }

async function abrir(page: Page, sesion: object, ruta: string, tramite: object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto(ruta)
}

/** El encabezado del trámite: el folio, el título y, si hay, el renglón de dirección y clave. */
const encabezado = (page: Page, titulo: string) =>
  page.locator('header').filter({ has: page.getByRole('heading', { level: 1, name: titulo }) })

for (const [quien, sesion, ruta] of [
  ['el ciudadano', ciudadano, `/mis-tramites/${FOLIO}`],
  ['el personal', gestor, `/personal/bandeja/${FOLIO}`],
] as const) {
  test(`KAT-28 · en un alta sin dirección ni clave, ${quien} no ve «· —» bajo el título`, async ({ page }) => {
    await abrir(page, sesion, ruta, detalle('alta', '', null))
    const cabeza = encabezado(page, 'Alta de predio')
    await expect(cabeza).toContainText(FOLIO)
    await expect(cabeza).not.toContainText('·')
    await expect(cabeza).not.toContainText('—')
  })
}

test('KAT-28 · un alta con dirección y sin clave muestra solo la dirección', async ({ page }) => {
  await abrir(page, ciudadano, `/mis-tramites/${FOLIO}`, detalle('alta', 'Diego Rivera 31', null))
  const cabeza = encabezado(page, 'Alta de predio')
  await expect(cabeza).toContainText('Diego Rivera 31')
  await expect(cabeza).not.toContainText('·')
  await expect(cabeza).not.toContainText('—')
})

test('KAT-28 · un trámite con predio sigue mostrando dirección y clave', async ({ page }) => {
  await abrir(page, ciudadano, `/mis-tramites/${FOLIO}`, detalle('no_adeudo', 'Benito Juárez 102', '0104000010100100200006'))
  const cabeza = encabezado(page, 'Constancia de no adeudo')
  await expect(cabeza).toContainText('Benito Juárez 102 · ')
  await expect(cabeza.locator('.font-mono').last()).toHaveText(/^01 040/)
})
