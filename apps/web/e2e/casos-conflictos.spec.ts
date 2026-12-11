import { expect, test, type Page } from '@playwright/test'

// #682, #684, #706: dos personas sobre el mismo trámite. API simulada.
const FOLIO = 'CAT-2026-000682'
const TRAMITE = `**/api/v1/tramites/${FOLIO}`
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }
const director = { ...gestor, rol: 'DIR', permisos: ['tramite:ver:todos', 'cedula:firmar:todos'] }
const conflicto = (detail: string) => ({
  status: 409,
  contentType: 'application/problem+json',
  body: JSON.stringify({ type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', status: 409, detail }),
})

async function preparar(page: Page, sesion: object, estado = 'en_revision') {
  const s = { estado, asignado: null as string | null, mio: false, documento: 'en_revision_manual' }
  const detalle = () => ({
    folio: FOLIO, tipo: 'cedula', estado: s.estado, fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12', titular: 'DEMO CIU',
    clave: null, direccion: 'Benito Juárez 102', eventos: [], asignado: s.asignado, mio: s.mio,
    requisitos: [
      { clave: 'PREDIAL', nombre: 'Predial', obligatorio: true, condicion: null, documento: { id: 9, estado: s.documento, mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' } },
    ],
  })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(TRAMITE, (r) => r.fulfill({ json: detalle() }))
  await page.route(`${TRAMITE}/caso`, (r) =>
    r.fulfill({ json: { asignado: s.asignado, mio: s.mio, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [], devolucion: null } }),
  )
  await page.route(`${TRAMITE}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  return { s, detalle }
}

test('#682 · si otro Gestor tomó el caso, se dice y la tarjeta se actualiza', async ({ page }) => {
  const { s } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/caso/tomar`, (r) => {
    s.asignado = 'Gema Gestora'
    return r.fulfill(conflicto('Este caso ahora lo lleva Gema Gestora'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Tomar caso' }).click()
  await expect(page.getByText('Este caso ahora lo lleva Gema Gestora')).toBeVisible()
  await expect(page.getByText('Gestor asignado: Gema Gestora.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Tomar caso' })).toHaveCount(0)
})

test('#682 · si otro Gestor ya aprobó el documento, se dice y el expediente se actualiza', async ({ page }) => {
  const { s } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => {
    s.documento = 'aprobado_manual'
    return r.fulfill(conflicto('Ese documento ya está aprobado'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Rechazar Predial' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('No se lee la fecha')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(page.getByText('Ese documento ya está aprobado')).toBeVisible()
  await expect(dialogo).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Aprobar Predial' })).toHaveCount(0)
})

test('#684 · revisar un documento de un caso libre avisa que ahora lo llevas', async ({ page }) => {
  const { s, detalle } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => {
    Object.assign(s, { documento: 'aprobado_manual', asignado: 'Yo', mio: true })
    return r.fulfill({ json: detalle() })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Está libre.')).toBeVisible()
  await page.getByRole('button', { name: 'Aprobar Predial' }).click()
  await expect(page.getByText('El caso estaba libre: ahora lo llevas tú')).toBeVisible()
  await expect(page.getByText('Lo llevas tú.', { exact: true })).toBeVisible()
})

test('#706 · si otro Director ya firmó, se dice y ya no se puede firmar', async ({ page }) => {
  const { s } = await preparar(page, director, 'por_autorizar')
  await page.route(`${TRAMITE}/firmar`, (r) => {
    s.estado = 'emitido'
    return r.fulfill(conflicto('trámite: no se puede «firmar» en estado «emitido»'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Firmar y emitir' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Firmar y emitir' }).click()
  await expect(page.getByText('Otro Director ya firmó este trámite')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Firmar y emitir' })).toHaveCount(0)
})
