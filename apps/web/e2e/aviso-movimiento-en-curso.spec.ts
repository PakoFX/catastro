import { expect, test, type Page } from '@playwright/test'

import { datosCuenta } from './datos-cuenta'

// #1072: con un movimiento en curso, la cédula y la constancia dicen por qué no se pueden pedir desde el inicio, con
// el mismo aviso que los movimientos (qué movimiento es, su folio con enlace y qué hacer). API simulada.
const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const FOLIO = 'CAT-2026-000044'
const predio = (movimiento_tipo: string | null) => ({
  uuid: A,
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
  movimiento_folio: FOLIO,
  movimiento_tipo,
})

async function abrir(page: Page, movimiento: string | null, cambios: object = {}, ruta = `/mis-predios/tramites?predio=${A}`) {
  let pedidos = 0
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [{ ...predio(movimiento), ...cambios }] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tramites', (r) => (pedidos++, r.fulfill({ status: 409, json: { status: 409 } })))
  await page.goto(ruta)
  return () => pedidos
}

test('#1072 · con una subdivisión en curso, la cédula y la constancia lo dicen desde el inicio y no se piden', async ({ page }) => {
  const pedidos = await abrir(page, 'subdivision')
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  for (const [boton, para] of [['Solicitar cédula catastral', 'la cédula catastral'], ['Constancia de no adeudo', 'la constancia de no adeudo']]) {
    const b = acciones.getByRole('button', { name: boton })
    await expect(b).toBeDisabled()
    await expect(b).toHaveAccessibleDescription(`Este predio tiene una subdivisión en curso: ${FOLIO}. Podrás pedir ${para} cuando termine.`)
  }
  await expect(acciones.getByRole('link', { name: FOLIO })).toHaveCount(3)
  await expect(acciones.getByRole('link', { name: FOLIO }).first()).toHaveAttribute('href', `/mis-tramites/${FOLIO}`)
  await expect(acciones).toContainText('Este predio tiene una subdivisión en curso: CAT-2026-000044. Podrás pedir otro movimiento cuando termine.')
  expect(pedidos()).toBe(0)
})

test('#1072 · un cambio de propietario en curso frena la cédula, la constancia y los movimientos (#1135)', async ({ page }) => {
  await abrir(page, 'cambio_propietario')
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('button', { name: 'Solicitar cédula catastral' })).toHaveAccessibleDescription(
    `Este predio tiene un cambio de propietario en curso: ${FOLIO}. Podrás pedir la cédula catastral cuando termine.`,
  )
  await expect(acciones.getByRole('heading', { name: 'Movimientos del predio' })).toBeVisible()
  await expect(acciones).toContainText(`Este predio tiene un cambio de propietario en curso: ${FOLIO}. Podrás pedir otro movimiento cuando termine.`)
  await expect(acciones.getByRole('link', { name: /Fusionar|Subdividir|Dar de baja/ })).toHaveCount(0)
})

test('#1135 · el cambio de propietario que pidió otra persona solo frena los movimientos, sin folio', async ({ page }) => {
  await abrir(page, 'cambio_propietario', { movimiento_folio: null })
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones).toContainText('Este predio tiene un cambio de propietario en curso. Podrás pedir otro movimiento cuando termine.')
  await expect(acciones.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeEnabled()
})

for (const [impedimento, folio, aviso] of [
  ['alta', FOLIO, `Este predio aún no está a tu nombre: podrás hacer trámites cuando se autorice su alta (${FOLIO}).`],
  ['sin_dueno', null, 'Este predio no tiene dueño en el padrón: acude a Catastro para regularizarlo y poder hacer trámites.'],
] as const) {
  test(`#1135 · RF-VIN-03 · sin adjudicar (${impedimento}) no se ofrece ningún trámite y se dice por qué`, async ({ page }) => {
    const cambios = { propio: false, impedimento, movimiento_folio: folio }
    await abrir(page, folio && 'alta', cambios)
    const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
    await expect(acciones).toHaveText(aviso)
    await expect(acciones.getByRole('button')).toHaveCount(0)
    await expect(acciones.getByRole('link')).toHaveCount(folio ? 1 : 0)
    // Tampoco entrando directo a la pantalla del movimiento.
    await page.goto(`/mis-predios/movimiento?tipo=baja&predio=${A}`)
    await expect(page.getByText(aviso)).toBeVisible()
    await expect(page.getByRole('button', { name: /Solicitar/ })).toHaveCount(0)
  })
}

test('#1135 · RF-VIN-05 · con el vínculo en revisión se dice que falta la aprobación del Gestor', async ({ page }) => {
  await page.route('**/api/v1/predios/vinculaciones?*', (r) =>
    r.fulfill({ json: [{ id: 1, estado: 'pendiente', colonia: 'Centro', tipo_predio: 'urbano', termina_en: '0001', creada_en: '2026-12-15T18:00:00Z', motivo: null, predio: null, clave: null, cuenta_nombre: null, cuenta_curp: null, cuenta_correo: null, dueno_nombre: null, dueno_curp: null }] }),
  )
  await abrir(page, null, {}, '/mis-predios/tramites?predio=01a1d405-582f-7a5c-aa4b-0cc1dec0070b')
  await expect(page.getByText('podrás hacer trámites cuando el Gestor apruebe el vínculo')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Ver la solicitud' })).toHaveAttribute('href', '/mis-predios/vincular')
})
