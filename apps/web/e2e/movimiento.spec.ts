import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'
import { datosCuenta } from './datos-cuenta'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'] }
const mio = (uuid: string, clave: string) => ({
  uuid,
  clave,
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
})
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const B = '01a1d405-582f-7a5c-aa4b-0cc1dec0070b'
const ficha = {
  ...mio(A, '0104000010100100700001'),
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '0.00',
  superficie_calc_m2: '100.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
}

test('RF-MOV-03 · la fusión abre su propia página y el rechazo aparece sin mover el formulario', async ({ page }) => {
  let soltar = () => {}
  const respuesta = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio(A, '0104000010100100700001'), mio(B, '0104000010100100700002')] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/tramites/movimiento', async (r) => {
    await respuesta
    await r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { type: 'about:blank', title: 'Datos inválidos', status: 422, campos: { predios: 'Los predios no colindan' } },
    })
  })
  await page.goto('/mis-predios?tipo=fusion')
  await page.getByRole('combobox', { name: 'Predio', exact: true }).click()
  await page.getByRole('option').first().click()
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  await expect(acciones.getByRole('link', { name: 'Fusionar con otro predio' })).toHaveCount(1)
  await acciones.getByRole('link', { name: 'Fusionar con otro predio' }).click()
  await expect(page).toHaveURL(/\/mis-predios\/movimiento\?/)
  await expect(page.getByRole('heading', { level: 1, name: 'Fusionar predios' })).toBeVisible()
  const dialogo = page.getByRole('region', { name: 'Fusionar predios' })
  await dialogo.getByRole('checkbox').check()
  await dialogo.getByRole('button', { name: 'Solicitar fusión' }).click()
  await sinBrincos(
    page,
    { titulo: page.getByRole('heading', { level: 1, name: 'Fusionar predios' }), enviar: dialogo.getByRole('button', { name: 'Solicitar fusión' }) },
    async () => {
      soltar()
      await expect(dialogo.getByText('Los predios no colindan')).toBeVisible()
    },
  )
})

test('#641 · con un movimiento en curso no se ofrece otro', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [{ ...mio(A, '0104000010100100700001'), movimiento_folio: 'CAT-2026-000044', movimiento_tipo: 'subdivision' }] }),
  )
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/mis-predios?tipo=fusion')
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })
  // #1072: el mismo aviso que en la cédula y la constancia: qué movimiento es y qué hacer.
  await expect(acciones).toContainText('Este predio tiene una subdivisión en curso: CAT-2026-000044. Podrás pedir otro movimiento cuando termine.')
  await expect(acciones.getByRole('link', { name: 'CAT-2026-000044' })).toHaveAttribute('href', '/mis-tramites/CAT-2026-000044')
  await expect(acciones.getByRole('link', { name: /Fusionar|Subdividir|Dar de baja/ })).toHaveCount(0)
})

test('EVE-1 · un predio que no es suyo no ofrece movimientos, y la fusión solo lista los suyos', async ({ page }) => {
  const C = '01a1d405-582f-7a5c-aa4b-0cc1dec0070c'
  const ajeno = (uuid: string, clave: string) => ({ ...mio(uuid, clave), colonia: 'Ajena', propio: false })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [mio(A, '0104000010100100700001'), ajeno(B, '0104000010100100700002'), mio(C, '0104000010100100700003')] }),
  )
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  for (const u of [A, B, C]) await page.route(`**/api/v1/predios/${u}`, (r) => r.fulfill({ json: ficha }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const acciones = page.getByRole('region', { name: 'Acciones del predio seleccionado' })

  // Ajeno (lo ve por seguimiento, instrumento o vínculo): documentos sí, movimientos no.
  await page.goto(`/mis-predios?predio=${B}&vista=tramites`)
  await expect(acciones.getByText('Solo el dueño del predio puede pedir fusión, subdivisión o baja.')).toBeVisible()
  await expect(acciones.getByRole('link', { name: 'Fusionar con otro predio' })).toHaveCount(0)
  await expect(acciones.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeVisible()

  // Suyo: la fusión ofrece solo el otro predio propio (C), no el ajeno (B).
  await page.goto(`/mis-predios?predio=${A}&vista=tramites`)
  await acciones.getByRole('link', { name: 'Fusionar con otro predio' }).click()
  const dialogo = page.getByRole('region', { name: 'Fusionar predios' })
  await expect(dialogo.getByRole('checkbox')).toHaveCount(1)
  // #689: son todos los suyos, colinden o no; eso lo comprueba el servidor al solicitar.
  await expect(dialogo.getByRole('group', { name: 'Tus otros predios' })).toBeVisible()
  await expect(dialogo.getByText(/Ajena/)).toHaveCount(0)
})

test('#865 · RF-MOV-05 · la baja sin causa pide la causa en español', async ({ page }) => {
  let pedida = false
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [], datos: datosCuenta } }),
  )
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio(A, '0104000010100100700001')] }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/seguimientos', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/tramites/movimiento', (r) => ((pedida = true), r.fulfill({ status: 500 })))
  await page.goto(`/mis-predios?tipo=baja&predio=${A}`)
  await page.getByRole('region', { name: 'Acciones del predio seleccionado' }).getByRole('link', { name: 'Dar de baja' }).click()
  const dialogo = page.getByRole('region', { name: 'Dar de baja el predio' })
  await dialogo.getByRole('button', { name: 'Solicitar baja' }).click()
  await expect(dialogo.getByRole('alert').filter({ hasText: 'Elige la causa de la baja' })).toBeVisible()
  await expect(dialogo.getByText(/Invalid input/)).toHaveCount(0)
  expect(pedida).toBe(false)
})
