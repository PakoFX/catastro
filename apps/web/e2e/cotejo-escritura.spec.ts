import { expect, test, type Page } from '@playwright/test'

// Cotejo de la escritura en la revisión del Gestor (RF-DOC-06, #675). API simulada, sin base.
const FOLIO = 'CAT-2026-000675'
const TRAMITE = `**/api/v1/tramites/${FOLIO}`

const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }
const caso = {
  asignado: null, mio: false, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null,
  causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [],
}
const problema = (status: number, cuerpo: object) => ({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, ...cuerpo }) })

async function abrir(page: Page, respuesta: () => { status: number; contentType: string; body: string }) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route(TRAMITE, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO, tipo: 'cedula', estado: 'en_revision', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12',
        titular: 'DEMO CIU', clave: null, direccion: 'Benito Juárez 102', eventos: [],
        requisitos: [
          { clave: 'ESCRITURA', nombre: 'Escritura', obligatorio: true, condicion: null, documento: { id: 9, estado: 'en_revision_manual', mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' } },
        ],
      },
    }),
  )
  await page.route(`${TRAMITE}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`${TRAMITE}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => r.fulfill(respuesta()))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Aprobar Escritura' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Titular en la escritura').fill('Demo Ciu')
  await dialogo.getByRole('button', { name: 'Cotejar y aprobar' }).click()
  return dialogo
}

test('#675 · un error de «motivo» que el diálogo no pide sale arriba, no en el titular', async ({ page }) => {
  const dialogo = await abrir(page, () =>
    problema(422, { type: 'validacion-fallida', title: 'Hay datos por corregir', campos: { motivo: 'El motivo es obligatorio' } }))
  await expect(dialogo.getByRole('alert').filter({ hasText: 'El motivo es obligatorio' })).toBeVisible()
  // El campo del titular no queda marcado: no hay nada que corregir ahí.
  await expect(dialogo.getByLabel('Titular en la escritura')).not.toHaveAttribute('aria-invalid', 'true')
})

test('RF-DOC-06 · si el titular no coincide, el aviso sale debajo de su campo', async ({ page }) => {
  const dialogo = await abrir(page, () =>
    problema(422, { type: 'validacion-fallida', title: 'Hay datos por corregir', campos: { titular_documento: 'El nombre no coincide con el titular' } }))
  await expect(dialogo.getByLabel('Titular en la escritura')).toHaveAttribute('aria-invalid', 'true')
  await expect(dialogo.getByText('El nombre no coincide con el titular')).toBeVisible()
})
