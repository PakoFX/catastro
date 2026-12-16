import { expect, test, type Page } from '@playwright/test'

import { datosCuenta } from './datos-cuenta'

// #1072: con un movimiento en curso, la cédula y la constancia dicen por qué no se pueden pedir desde el inicio, con
// el mismo aviso que los movimientos (qué movimiento es, su folio con enlace y qué hacer). API simulada.
const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const FOLIO = 'CAT-2026-000044'
const predio = (movimiento_tipo: string) => ({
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

async function abrir(page: Page, movimiento: string) {
  let pedidos = 0
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio(movimiento)] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tramites', (r) => (pedidos++, r.fulfill({ status: 409, json: { status: 409 } })))
  await page.goto(`/mis-predios/tramites?predio=${A}`)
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

test('#1072 · un cambio de propietario en curso frena la cédula y la constancia, pero no oculta los movimientos', async ({ page }) => {
  await abrir(page, 'cambio_propietario')
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('button', { name: 'Solicitar cédula catastral' })).toHaveAccessibleDescription(
    `Este predio tiene un cambio de propietario en curso: ${FOLIO}. Podrás pedir la cédula catastral cuando termine.`,
  )
  await expect(acciones.getByRole('heading', { name: 'Movimientos del predio' })).toBeVisible()
  await expect(acciones).not.toContainText('Podrás pedir otro movimiento')
})
