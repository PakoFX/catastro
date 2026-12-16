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
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse`, (r) => r.fulfill({ json: { estado: 'listo' } }))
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

test('#864 · RF-TRA-03 · un trámite anterior al acuse dice «Sin acuse de recibo» y no se queda preguntando', async ({ page }) => {
  await page.clock.install()
  await simularApi(page, 'cedula')
  let preguntas = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse`, (r) => {
    preguntas++
    return r.fulfill({ json: { estado: 'sin_acuse' } })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  const boton = page.getByRole('button', { name: /acuse de recibo/ })
  await expect(boton).toHaveText(/Sin acuse de recibo/)
  await expect(boton).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Reintentar' })).toHaveCount(0)
  const hechas = preguntas
  await page.clock.runFor(30_000)
  expect(preguntas).toBe(hechas)
})

test('#1140 · si el acuse tarda más de 2 minutos lo dice y «Reintentar» vuelve a preguntar', async ({ page }) => {
  await page.clock.install()
  await simularApi(page, 'cedula')
  let preguntas = 0
  let estado = 'preparando'
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse`, (r) => {
    preguntas++
    return r.fulfill({ json: { estado } })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  const boton = page.getByRole('button', { name: /acuse de recibo/ })
  await expect(boton).toHaveText(/Preparando acuse de recibo/)
  await expect(page.getByText('El acuse de recibo está tardando más de lo normal.')).toHaveCount(0)
  // Sigue preguntando cada 3 s mientras se prepara.
  await expect.poll(() => preguntas).toBeGreaterThanOrEqual(1)
  await page.clock.runFor(3_000)
  await expect.poll(() => preguntas).toBeGreaterThanOrEqual(2)
  // Pasados los 2 minutos, la siguiente respuesta ya lo avisa.
  await page.clock.runFor(120_000)
  await expect(async () => {
    await page.clock.runFor(3_000)
    await expect(page.getByText('El acuse de recibo está tardando más de lo normal.')).toBeVisible({ timeout: 500 })
  }).toPass({ timeout: 15_000 })
  // Y deja de preguntar solo.
  const hechas = preguntas
  await page.clock.runFor(30_000)
  expect(preguntas).toBe(hechas)

  estado = 'listo'
  await page.getByRole('button', { name: 'Reintentar' }).click()
  await expect(page.getByRole('link', { name: /Descargar acuse de recibo/ })).toBeVisible()
  await expect(page.getByText('El acuse de recibo está tardando más de lo normal.')).toHaveCount(0)
})

test('#1140 · si el acuse falló lo dice y «Reintentar» pide otro intento hasta que sale', async ({ page }) => {
  await simularApi(page, 'cedula')
  let estado = 'fallido'
  let reintentos = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse`, (r) => r.fulfill({ json: { estado } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse/reintentar`, (r) => {
    reintentos++
    estado = 'preparando'
    return r.fulfill({ json: { estado } })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByRole('alert').filter({ hasText: 'No se pudo preparar el acuse de recibo.' })).toBeVisible()
  await expect(page.getByRole('button', { name: /Preparando acuse de recibo/ })).toBeDisabled()

  await page.getByRole('button', { name: 'Reintentar' }).click()
  await expect.poll(() => reintentos).toBe(1)
  await expect(page.getByText('No se pudo preparar el acuse de recibo.')).toHaveCount(0)
  // El worker lo emite: la siguiente pregunta (cada 3 s) ya lo encuentra.
  estado = 'listo'
  await expect(page.getByRole('link', { name: /Descargar acuse de recibo/ })).toBeVisible({ timeout: 10_000 })
})

test('#1140 · ya pagado, el recibo oficial aparece solo en cuanto se emite, sin recargar', async ({ page }) => {
  await simularApi(page, 'cedula', 'pagado')
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...ciudadano, permisos: [...ciudadano.permisos, 'pago:pagar:propios'] } }))
  let preguntas = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => {
    preguntas++
    // El worker todavía no lo emite en las primeras preguntas.
    return r.fulfill({ json: preguntas < 3 ? [] : [{
      folio: 'REC-2026-0000001', emitido_en: '2026-12-16T06:17:04Z', estado: 'vigente', tipo_recibo: 'Derechos catastrales', pdf_disponible: true,
    }] })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Todavía no hay recibos oficiales para este trámite.')).toBeVisible()
  await expect(page.getByRole('button', { name: /Descargar PDF REC-2026-0000001/ })).toBeVisible({ timeout: 15_000 })
})
