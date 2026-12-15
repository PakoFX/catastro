import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'
import { datosCuenta } from './datos-cuenta'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const sinPredios = async (page: import('@playwright/test').Page) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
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
  await page.getByRole('link', { name: 'Cambio de propietario' }).click()
  // Su propia pantalla, no un diálogo.
  await expect(page).toHaveURL(/\/mis-predios\/cambio-propietario$/)
  const dialogo = page.getByRole('region', { name: 'Cambio de propietario' })
  const clave = dialogo.getByLabel('Clave catastral')
  await clave.fill('123')
  await clave.blur()
  await expect(dialogo.getByText('La clave catastral son 22 dígitos')).toBeVisible()
  await clave.fill('01 040 0001 01 001 007 00001')
  await dialogo.getByRole('button', { name: 'Iniciar trámite' }).click()
  await sinBrincos(
    page,
    { titulo: page.getByRole('heading', { name: 'Cambio de propietario', level: 1 }), enviar: dialogo.getByRole('button', { name: 'Iniciar trámite' }) },
    async () => {
      soltar()
      await expect(dialogo.getByText('Ya tienes una solicitud abierta con esa clave')).toBeVisible()
    },
  )
  expect(enviada).toBe('0104000010100100700001')
})

test('#1062 · con menos del 100 % quien transmite es obligatorio, y el error sale hasta enviar', async ({ page }) => {
  let enviado: unknown
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tramites/cambio-propietario', (r) => {
    enviado = r.request().postDataJSON()
    return r.fulfill({ status: 409, contentType: 'application/problem+json', json: { type: 'about:blank', title: 'Conflicto', status: 409, detail: 'Ya tienes una solicitud abierta con esa clave' } })
  })
  await page.goto('/mis-predios/cambio-propietario')
  const region = page.getByRole('region', { name: 'Cambio de propietario' })
  const parte = region.getByLabel('Parte que recibes (%)')
  const transmite = region.getByLabel('CURP o RFC de quien transmite')
  const enviar = region.getByRole('button', { name: 'Iniciar trámite' })
  const error = region.getByText('Escribe la CURP o el RFC de quien transmite', { exact: true })
  await region.getByLabel('Clave catastral').fill('0104000010100100700001')
  await expect(region.getByText('(opcional)')).toBeVisible()

  await sinBrincos(page, { transmite, enviar }, async () => {
    await parte.fill('70')
    await expect(region.getByText('Obligatorio porque recibes menos del 100 %.')).toBeVisible()
  })
  await expect(region.getByText('(opcional)')).toHaveCount(0)
  await expect(transmite).toHaveAttribute('aria-required', 'true')
  // Pasar por el campo sin escribir no lo pone en rojo.
  await transmite.focus()
  await transmite.blur()
  await expect(transmite).toHaveAttribute('aria-invalid', 'false')
  await enviar.click()
  await expect(error).toBeVisible()
  expect(enviado).toBeUndefined()

  // Con 100 % vuelve a ser opcional y el error se quita.
  await parte.fill('100')
  await expect(error).toHaveCount(0)
  await expect(region.getByText('(opcional)')).toBeVisible()

  await parte.fill('70')
  await transmite.fill('HEMR780412HVERRN04')
  await enviar.click()
  await expect(region.getByText('Ya tienes una solicitud abierta con esa clave')).toBeVisible()
  expect(enviado).toMatchObject({ porcentaje: 70, transmite: 'HEMR780412HVERRN04' })
})

test('#1064 · en una herencia, el formulario dice que cada heredero pide su parte', async ({ page }) => {
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.goto('/mis-predios/cambio-propietario')
  const region = page.getByRole('region', { name: 'Cambio de propietario' })
  await expect(region.getByText('Cada heredero pide su parte desde su cuenta', { exact: false })).toBeVisible()
  const parte = region.getByLabel('Parte que recibes (%)')
  await expect(parte).toHaveAccessibleDescription(/Del predio completo/)
  const motivo = region.getByLabel('Motivo')
  // En escritorio van lado a lado, a la misma altura.
  if (test.info().project.name === 'escritorio') expect((await motivo.boundingBox())!.y).toBeCloseTo((await parte.boundingBox())!.y, 0)
  const ayuda = region.getByText('Solo tu parte del predio completo. Los demás herederos piden la suya.')
  await sinBrincos(page, { parte, transmite: region.getByLabel('CURP o RFC de quien transmite'), enviar: region.getByRole('button', { name: 'Iniciar trámite' }) }, async () => {
    await motivo.click()
    await page.getByRole('option', { name: 'Herencia' }).click()
    await expect(ayuda).toBeVisible()
  })
  expect((await new AxeBuilder({ page }).include('main').analyze()).violations).toEqual([])
})

test('RF-MOV-01 · el alta exige colonia y omite los campos opcionales vacíos', async ({ page }) => {
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/colonias', (r) => r.fulfill({
    json: [{ id: 12, nombre: 'Centro', codigo_postal: '96400', bbox: [-94.47, 18.13, -94.45, 18.15] }],
  }))
  await page.route('**/api/v1/tramites/alta', (r) => r.fulfill({
    status: 422,
    contentType: 'application/problem+json',
    json: { type: 'about:blank', title: 'Colonia no disponible', status: 422, campos: { colonia_id: 'Elige otra colonia' } },
  }))

  await page.goto('/mis-predios')
  await page.getByText('Agregar predios', { exact: true }).click()
  await page.getByRole('link', { name: 'Agregar solicitud de predio', exact: true }).click()
  const dialogo = page.getByRole('region', { name: 'Dar de alta un predio' })
  await dialogo.getByLabel(/Superficie según la escritura/).fill('120')
  // Quien no sabe ubicarlo en el mapa lo dice y escribe la calle; la colonia la elige de la lista.
  await dialogo.getByLabel('No puedo marcarlo en el mapa').check()
  await expect(dialogo.getByRole('region', { name: 'Mapa para marcar tu terreno' })).toHaveCount(0)
  await dialogo.getByLabel('Calle', { exact: true }).fill('Hidalgo')
  await dialogo.getByLabel('Número exterior').fill('12')
  const enviar = dialogo.getByRole('button', { name: 'Solicitar alta' })
  await enviar.click()
  await expect(dialogo.getByText('Elige la colonia', { exact: true })).toBeVisible()
  await dialogo.getByRole('textbox', { name: 'Colonia' }).fill('centro')
  await dialogo.getByRole('button', { name: 'Centro', exact: true }).click()
  const solicitud = page.waitForRequest((r) => r.url().endsWith('/api/v1/tramites/alta') && r.method() === 'POST')
  await enviar.click()
  const cuerpo = (await solicitud).postDataJSON()
  expect(cuerpo.colonia_id).toBe(12)
  expect(cuerpo.domicilio).toBe('Hidalgo 12')
  expect(cuerpo).not.toHaveProperty('punto')
  expect(cuerpo).not.toHaveProperty('terreno')
  await expect(dialogo.getByText('Elige otra colonia', { exact: true })).toBeVisible()
})

test('RF-MOV-02 · EVE-9 · el dueño ve el cambio pedido y se opone', async ({ page }) => {
  let opuesta = false
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) =>
    r.fulfill({ json: [{ folio: 'CAT-2026-000321', clave: '0104000010100100700001', comprador: 'LUIS PÉREZ', plazo: '2026-11-20', opuesta, vecino: false }] }),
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
  await expect(page.getByText('Ya registraste tu oposición; el Director resolverá.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Oponerme' })).toHaveCount(0)
})

test('RF-MOV-02 · EVE-9 · el vecino solo ve la clave del predio colindante y el plazo', async ({ page }) => {
  let opuesta = false
  await sinPredios(page)
  await page.route('**/api/v1/predios/mios/oposiciones', (r) =>
    r.fulfill({ json: [{ folio: 'CAT-2026-000321', clave: '0104000010100100700001', comprador: null, plazo: '2026-11-20', opuesta, vecino: true }] }),
  )
  await page.route('**/api/v1/tramites/CAT-2026-000321/oposicion', (r) => {
    opuesta = r.request().postDataJSON().motivo.length >= 10
    return r.fulfill({ status: 204 })
  })
  await page.goto('/mis-predios')
  const aviso = page.getByRole('alert').filter({ hasText: 'Cambio de propietario junto a tu predio' })
  await expect(aviso).toContainText('Pidieron poner a otro nombre el predio 01 040 0001 01 001 007 00 00 1, junto al tuyo.')
  await expect(aviso).toContainText('Si el cambio te afecta, oponte a más tardar el 20 de noviembre de 2026.')
  await expect(aviso).not.toContainText('CAT-2026-000321')
  await expect(aviso).not.toContainText('null')
  await aviso.getByRole('button', { name: 'Oponerme' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('La barda invade mi predio por el lado este')
  await dialogo.getByRole('button', { name: 'Oponerme' }).click()
  await expect(dialogo).toBeHidden()
  await expect(aviso).toContainText('Ya registraste tu oposición; el Director resolverá.')
})
