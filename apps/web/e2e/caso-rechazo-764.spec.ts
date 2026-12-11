import { expect, test } from '@playwright/test'

// #764 (ERS §8.1): el Gestor que lleva el caso lo rechaza con motivo también en «observaciones» y «por pagar». API simulada.
const FOLIO = 'CAT-2026-000764'

function simular(page: import('@playwright/test').Page, estado: string, rechazos: string[]) {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] } }),
  )
  void page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO,
        tipo: 'cedula',
        estado,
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
  void page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { asignado: 'Gema Gestora', mio: true, falta_aceptar: false, visitas: [], tipos_documento: [], devolucion: null, movimientos: [] } }),
  )
  void page.route(`**/api/v1/tramites/${FOLIO}/rechazar`, (r) => {
    rechazos.push((r.request().postDataJSON() as { motivo: string }).motivo)
    return r.fulfill({ status: 204 })
  })
}

for (const [estado, aviso] of [
  ['observaciones', null],
  ['por_pagar', 'Su orden de pago se cancela'],
] as const) {
  test(`#764 · el Gestor rechaza con motivo un trámite en «${estado}»`, async ({ page }) => {
    const rechazos: string[] = []
    simular(page, estado, rechazos)
    await page.goto(`/personal/bandeja/${FOLIO}`)
    await page.getByRole('button', { name: 'Rechazar trámite' }).click()
    const dialogo = page.getByRole('dialog')
    if (aviso) await expect(dialogo).toContainText(aviso)
    else await expect(dialogo).not.toContainText('orden de pago')
    await dialogo.getByRole('textbox').fill('El solicitante pidió otro trámite por error')
    await dialogo.getByRole('button', { name: 'Rechazar' }).click()
    await expect.poll(() => rechazos).toEqual(['El solicitante pidió otro trámite por error'])
  })
}

test('#764 · ya pagado, el Gestor no ve «Rechazar trámite»', async ({ page }) => {
  simular(page, 'pagado', [])
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('heading', { name: 'Caso', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Rechazar trámite' })).toHaveCount(0)
})
