import { expect, test, type Page } from '@playwright/test'

// #677 (RF-TRA-03): el acuse de recibo se descarga en todos los trámites que pide alguien. API simulada, sin base.
const FOLIO = 'CAT-2026-000677'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'documento:subir:propios'] }
const caso = {
  asignado: null,
  mio: false,
  motivo_cambio: null,
  porcentaje: null,
  transmite: null,
  clave_solicitada: null,
  causa_baja: null,
  falta_aceptar: false,
  visitas: [],
  tipos_documento: [],
}
const tramite = (tipo: string) => ({
  folio: FOLIO,
  tipo,
  estado: 'recibido',
  fecha_solicitud: '2026-12-11T15:00:00Z',
  fecha_limite: '2027-01-15',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Benito Juárez 102',
  eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-12-11T15:00:00Z', quien: 'Solicitante' }],
  cancelacion: { puede: true, hasta: null, motivo: null },
  requisitos: [{ clave: 'INE', nombre: 'Identificación oficial', obligatorio: true, condicion: null, documento: null }],
})

async function simularApi(page: Page, tipo: string) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite(tipo) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse/pdf`, (r) => r.fulfill({ status: 200, contentType: 'application/pdf', body: '%PDF-1.4 acuse' }))
}

for (const tipo of ['alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja']) {
  test(`#677 · RF-TRA-03 · el trámite de ${tipo} tiene su acuse de recibo`, async ({ page }) => {
    await simularApi(page, tipo)
    await page.goto(`/mis-tramites/${FOLIO}`)
    const acuse = page.getByRole('link', { name: /Descargar acuse de recibo/ })
    await expect(acuse).toBeVisible()
    await expect(acuse).toHaveAttribute('href', `/api/v1/tramites/${FOLIO}/acuse/pdf`)
  })
}
