import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const sinPredios = async (page: import('@playwright/test').Page) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [] } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

test('RF-MOV-02 · el comprador pide el cambio con la clave; el rechazo aparece sin mover el diálogo', async ({ page }) => {
  let soltar = () => {}
  const respuesta = new Promise<void>((r) => (soltar = r))
  let enviada = ''
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tramites/cambio-propietario', async (r) => {
    enviada = r.request().postDataJSON().clave
    await respuesta
    await r.fulfill({
      status: 409,
      contentType: 'application/problem+json',
      json: { type: 'about:blank', title: 'Conflicto', status: 409, detail: 'Ya tienes una solicitud abierta con esa clave' },
    })
  })
  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('button', { name: 'Cambio de propietario' }).click()
  const dialogo = page.getByRole('dialog')
  const clave = dialogo.getByLabel('Clave catastral')
  await clave.fill('123')
  await clave.blur()
  await expect(dialogo.getByText('La clave catastral son 22 dígitos')).toBeVisible()
  await clave.fill('01 040 0001 01 001 007 00001')
  await dialogo.getByRole('button', { name: 'Iniciar trámite' }).click()
  await sinBrincos(
    page,
    { titulo: dialogo.getByRole('heading', { name: 'Cambio de propietario' }), enviar: dialogo.getByRole('button', { name: 'Iniciar trámite' }) },
    async () => {
      soltar()
      await expect(dialogo.getByText('Ya tienes una solicitud abierta con esa clave')).toBeVisible()
    },
  )
  expect(enviada).toBe('0104000010100100700001')
})

test('RF-MOV-02 · EVE-9 · el dueño o un vecino ve el cambio pedido y se opone', async ({ page }) => {
  let opuesta = false
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) =>
    r.fulfill({ json: [{ folio: 'CAT-2026-000321', clave: '0104000010100100700001', comprador: 'LUIS PÉREZ', plazo: '2026-11-20', opuesta }] }),
  )
  await page.route('**/api/v1/tramites/CAT-2026-000321/oposicion', (r) => {
    opuesta = r.request().postDataJSON().motivo.length >= 10
    return r.fulfill({ status: 204 })
  })
  await page.goto('/mis-predios')
  await expect(page.getByText(/LUIS PÉREZ pidió poner a su nombre/)).toBeVisible()
  await expect(page.getByText(/oponte a más tardar el 20 de noviembre de 2026/)).toBeVisible()
  await page.getByRole('button', { name: 'Oponerme' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('Nunca vendí este predio')
  await dialogo.getByRole('button', { name: 'Oponerme' }).click()
  await expect(dialogo).toBeHidden()
  await expect(page.getByText('Ya hay una oposición registrada; el Director resolverá.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Oponerme' })).toHaveCount(0)
})
