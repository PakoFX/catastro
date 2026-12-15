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
// RF-TRA-03: el acuse sale al enviar el expediente; en «recibido» todavía no hay.
const tramite = (tipo: string, estado = 'en_revision') => ({
  folio: FOLIO,
  tipo,
  estado,
  fecha_solicitud: '2026-12-11T15:00:00Z',
  fecha_limite: '2027-01-15',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Benito Juárez 102',
  eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-12-11T15:00:00Z', quien: 'Solicitante' }],
  cancelacion: { puede: true, hasta: null, motivo: null },
  requisitos: [{ clave: 'INE', nombre: 'Identificación oficial', obligatorio: true, condicion: null, documento: null }],
})

async function simularApi(page: Page, tipo: string, estado?: string) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite(tipo, estado) }))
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

test('RF-TRA-03 · antes de enviar el expediente no hay acuse, y va debajo del Historial al enviarlo', async ({ page, isMobile }) => {
  await simularApi(page, 'cedula', 'recibido')
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByRole('heading', { name: 'Historial', exact: true })).toBeVisible()
  await expect(page.getByText(/acuse de recibo/)).toHaveCount(0)

  await page.unrouteAll({ behavior: 'ignoreErrors' })
  await simularApi(page, 'cedula')
  await page.reload()
  const acuse = page.getByRole('link', { name: /Descargar acuse de recibo/ })
  await expect(acuse).toBeVisible()
  if (!isMobile) {
    const historial = (await page.getByRole('heading', { name: 'Historial', exact: true }).boundingBox())!
    expect((await acuse.boundingBox())!.y).toBeGreaterThan(historial.y)
    expect((await acuse.boundingBox())!.x).toBeGreaterThanOrEqual(historial.x - 24)
  }
})

test('#864 · RF-TRA-03 · un trámite sin acuse deja de decir «Preparando…» a los 2 minutos', async ({ page }) => {
  await page.clock.install()
  await simularApi(page, 'cedula')
  let preguntas = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse/pdf`, (r) => {
    preguntas++
    return r.fulfill({ status: 404, contentType: 'application/problem+json', json: { type: 'no-encontrado', title: 'No encontrado', status: 404 } })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  const boton = page.getByRole('button', { name: /acuse de recibo/ })
  await expect(boton).toHaveText(/Preparando acuse de recibo/)
  // Una pregunta cada 3 s: se adelanta el reloj y se espera a que llegue cada una.
  for (let i = 1; i < 40; i++) {
    await expect.poll(() => preguntas).toBeGreaterThanOrEqual(i)
    await page.clock.runFor(3_000)
  }
  await expect.poll(() => preguntas).toBeGreaterThanOrEqual(40)
  await expect(boton).toHaveText(/Sin acuse de recibo/)
  await expect(boton).toBeDisabled()
  // Y deja de preguntar.
  const hechas = preguntas
  await page.clock.runFor(30_000)
  expect(preguntas).toBe(hechas)
})
