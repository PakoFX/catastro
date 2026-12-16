import { expect, test } from '@playwright/test'

// #858: el Gestor sabe que el solicitante volvió a subir un documento rechazado. API simulada.
const FOLIO = 'CAT-2026-000858'
const TRAMITE = `**/api/v1/tramites/${FOLIO}`
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }
const resumen = {
  folio: FOLIO, tipo: 'cedula', estado: 'en_revision', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12',
  titular: 'DEMO CIU', clave: null, direccion: 'Benito Juárez 102', asignado: 'DEMO GES', dias_habiles: 10, devolucion: null, orden: null, mio: true,
}

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
})

test('#858 · la bandeja marca el caso con documentos corregidos', async ({ page }) => {
  await page.route('**/api/v1/tramites?*', (r) =>
    r.fulfill({ json: { elementos: [{ ...resumen, corregidos: 2 }, { ...resumen, folio: 'CAT-2026-000859', corregidos: 0 }], total: 2 } }))
  await page.goto('/personal/bandeja')
  await expect(page.getByRole('row').filter({ hasText: FOLIO })).toContainText('2 documentos corregidos')
  await expect(page.getByRole('row').filter({ hasText: 'CAT-2026-000859' })).not.toContainText('corregido')
})

test('#858 · el expediente pone el documento nuevo junto al motivo del rechazado', async ({ page }) => {
  await page.route(TRAMITE, (r) =>
    r.fulfill({
      json: {
        ...resumen, eventos: [], corregidos: 1,
        requisitos: [
          {
            clave: 'INE', nombre: 'Identificación oficial (INE)', obligatorio: true, condicion: null,
            documento: {
              id: 9, estado: 'en_revision_manual', mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-11T10:00:00Z',
              de_mi_identidad: false, anterior: { motivo: 'La copia no se lee', subido_en: '2026-12-09T15:05:00Z' },
            },
          },
        ],
      },
    }),
  )
  await page.route(`${TRAMITE}/caso`, (r) =>
    r.fulfill({ json: { asignado: null, mio: true, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null, causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [] } }))
  await page.route(`${TRAMITE}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText(/El anterior se rechazó por: «La copia no se lee»\. Este es el corregido, subido el/)).toBeVisible()
})
