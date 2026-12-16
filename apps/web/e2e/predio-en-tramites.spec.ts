import { expect, test, type Page } from '@playwright/test'

// #1116: el predio de un trámite sale aunque el ciudadano ya no lo vea (lo vendió, se dio de baja…): la clave y la
// dirección guardadas en el trámite y, en gris, por qué. API simulada, sin base.
const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios'] }
const CLAVE = '010400001120260010000' + '5'

const fila = (folio: string, extra: Record<string, unknown>) => ({
  folio, tipo: 'cedula', estado: 'emitido', fecha_solicitud: '2026-12-10T15:00:00Z', fecha_limite: '2027-01-10',
  titular: 'DEMO CIU', predio_uuid: null, clave: CLAVE, direccion: 'Las Barrillas 12', asignado: null, dias_habiles: null,
  devolucion: null, orden: null, mio: null, corregidos: null, ...extra,
})

async function sesion(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
}

test('#1116 · Mis trámites dice sobre qué predio fue cada trámite y por qué ya no es suyo', async ({ page }) => {
  await sesion(page)
  const elementos = [
    fila('CAT-2026-000041', { predio_uuid: '01a26388-ba8f-73f5-86c3-eb97e45ecc90' }),
    fila('CAT-2026-000042', { predio_situacion: 'desvinculado' }),
    fila('CAT-2026-000043', { predio_situacion: 'transferido' }),
    fila('CAT-2026-000044', { predio_situacion: 'baja' }),
    fila('CAT-2026-000045', { clave: null, direccion: null, predio_situacion: 'baja' }),
  ]
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos, total: elementos.length } }))
  await page.goto('/mis-tramites')

  const predio = (folio: string) => page.getByRole('row').filter({ hasText: folio })
  await expect(predio('CAT-2026-000041')).toContainText('Las Barrillas 12')
  await expect(predio('CAT-2026-000041')).toContainText('01 040 0001 12 026 001 00 00 5')
  for (const [folio, etiqueta] of [
    ['CAT-2026-000042', 'Ya no está vinculado a tu cuenta'],
    ['CAT-2026-000043', 'Transferido a otro propietario'],
    ['CAT-2026-000044', 'Predio dado de baja'],
  ]) {
    await expect(predio(folio)).toContainText('Las Barrillas 12')
    await expect(predio(folio)).toContainText('01 040 0001 12 026 001 00 00 5')
    await expect(predio(folio)).toContainText(etiqueta)
  }
  await expect(predio('CAT-2026-000041')).not.toContainText(/vinculado|Transferido|dado de baja/)
  // Sin ningún dato: «Predio no disponible», no «—».
  await expect(predio('CAT-2026-000045')).toContainText('Predio no disponible')
  await expect(predio('CAT-2026-000045')).toContainText('Predio dado de baja')
})

test('#1116 · el detalle del trámite también dice sobre qué predio fue y por qué ya no es suyo', async ({ page }) => {
  const FOLIO = 'CAT-2026-000043'
  await sesion(page)
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({
    json: {
      ...fila(FOLIO, { predio_situacion: 'transferido', estado: 'en_revision' }),
      eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-12-10T15:00:00Z', quien: 'Solicitante' }],
      cancelacion: null,
      requisitos: [],
    },
  }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { mio: false, falta_aceptar: false, visitas: [], tipos_documento: [] } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/acuse`, (r) => r.fulfill({ json: { estado: 'listo' } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const encabezado = page.locator('header').filter({ has: page.getByRole('heading', { level: 1 }) })
  await expect(encabezado).toContainText('Las Barrillas 12')
  await expect(encabezado).toContainText('01 040 0001 12 026 001 00 00 5')
  await expect(encabezado).toContainText('Transferido a otro propietario')
})
