import { expect, test } from '@playwright/test'

// MIG-15 (#453, ADR-0011): el Administrador tiene la Bandeja en su menú, asigna un caso con motivo y no ve firmar ni capturar. API simulada.
const FOLIO = 'CAT-2026-000906'
const PERMISOS = ['usuario:administrar:todos', 'bitacora:leer:todos', 'tramite:ver:todos', 'caso:reasignar:todos']

test('MIG-15 · el Administrador entra a la Bandeja desde su menú y asigna un caso libre con motivo', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: PERMISOS } }),
  )
  await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [{ id: 7, nombre: 'Rosa Relevo', abiertos: 2 }] }))
  await page.route('**/api/v1/tramites?*', (r) =>
    r.fulfill({
      json: {
        elementos: [
          {
            folio: FOLIO,
            tipo: 'cedula',
            estado: 'en_revision',
            fecha_solicitud: '2026-12-09T09:00:00Z',
            fecha_limite: '2026-12-31',
            titular: 'DEMO CIU',
            clave: null,
            asignado: null,
            dias_habiles_restantes: 10,
          },
        ],
        total: 1,
      },
    }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO,
        tipo: 'cedula',
        estado: 'en_revision',
        fecha_solicitud: '2026-12-09T09:00:00Z',
        fecha_limite: '2026-12-31',
        titular: 'DEMO CIU',
        clave: null,
        direccion: 'Calle Prueba 12',
        eventos: [],
        requisitos: [],
      },
    }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { asignado: null, mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] } }),
  )
  let asignado: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso/reasignar`, (r) => {
    asignado = r.request().postDataJSON()
    return r.fulfill({ json: { asignado: 'Rosa Relevo', mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] } })
  })

  await page.goto('/personal')
  await page.getByRole('navigation', { name: 'Secciones' }).getByRole('link', { name: 'Bandeja de trámites' }).click()
  await expect(page).toHaveURL(/\/personal\/bandeja/)
  await expect(page.getByLabel('Gestor')).toBeVisible()
  await page.getByRole('link', { name: FOLIO }).first().click()
  await expect(page).toHaveURL(new RegExp(`/personal/bandeja/${FOLIO}`))

  await page.getByLabel('Gestor que lo recibe').click()
  await page.getByRole('option', { name: /Rosa Relevo/ }).click()
  await page.getByRole('button', { name: 'Reasignar' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('Nadie lo tomó en la mañana')
  await dialogo.getByRole('button', { name: 'Reasignar' }).click()
  await expect(dialogo).toBeHidden()
  expect(asignado).toEqual({ gestor: 7, motivo: 'Nadie lo tomó en la mañana' })

  // No firma, no captura y no trabaja el caso: eso es del Director y del Gestor.
  await expect(page.getByRole('button', { name: /Firmar/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Tomar el caso|Tomar caso/ })).toHaveCount(0)
  await expect(page.getByText('Captura de la cédula')).toHaveCount(0)
})
