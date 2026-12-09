import { expect, test, type Page } from '@playwright/test'

// Expediente del ciudadano en «Mis trámites» (RF-DOC-01). API simulada, sin base.
const FOLIO = 'CAT-2026-000292'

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
const requisito = (clave: string, nombre: string, obligatorio: boolean) => ({ clave, nombre, obligatorio, condicion: null, documento: null })
const alta = {
  folio: FOLIO,
  tipo: 'alta',
  estado: 'recibido',
  fecha_solicitud: '2026-12-09T15:00:00Z',
  fecha_limite: '2027-01-12',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Benito Juárez 102',
  eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-12-09T15:00:00Z', quien: 'Solicitante' }],
  requisitos: [requisito('INE', 'Identificación oficial', true), requisito('CARTA_PODER', 'Carta poder', false)],
}

async function simularApi(page: Page, detalle: () => object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle() }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
}

const problema = (status: number, cuerpo: object) => ({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, ...cuerpo }) })
const foto = { name: 'ine.heic', mimeType: 'image/heic', buffer: Buffer.from('ftypheic') }

test('DIO-10 · RF-DOC-01 · un archivo con formato no válido dice qué formatos se aceptan', async ({ page }) => {
  await simularApi(page, () => alta)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) =>
    r.fulfill(problema(422, { type: 'validacion-fallida', title: 'Hay datos por corregir', campos: { archivo: 'Solo se aceptan PDF, JPG o PNG' } })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  const entrada = page.locator('input[type="file"]').first()
  await expect(entrada).toHaveAttribute('accept', '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png')
  await entrada.setInputFiles(foto)
  await expect(page.getByText('Solo se aceptan PDF, JPG o PNG', { exact: true })).toBeVisible()
  await expect(page.getByText('Hay datos por corregir')).toHaveCount(0)
})

test('DIO-10 · RF-DOC-01 · un conflicto sin campos dice su motivo', async ({ page }) => {
  await simularApi(page, () => alta)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) =>
    r.fulfill(problema(409, { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', detail: 'Ese documento ya está en revisión' })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  await page.locator('input[type="file"]').first().setInputFiles(foto)
  await expect(page.getByText('Ese documento ya está en revisión', { exact: true })).toBeVisible()
})
