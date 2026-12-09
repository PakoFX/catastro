import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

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

test('RF-MOV-03 · el rechazo de la fusión aparece sin mover el diálogo', async ({ page }) => {
  let soltar = () => {}
  const respuesta = new Promise<void>((r) => (soltar = r))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({ json: { probada: true, tipo_persona: 'fisica', estado: 'validada', documentos: [] } }),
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
  await expect(acciones.getByRole('button')).toHaveCount(1)
  await acciones.getByRole('button', { name: 'Fusionar con otro predio' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByRole('checkbox').check()
  await dialogo.getByRole('button', { name: 'Solicitar fusión' }).click()
  await sinBrincos(
    page,
    { titulo: dialogo.getByRole('heading', { name: 'Fusionar predios' }), enviar: dialogo.getByRole('button', { name: 'Solicitar fusión' }) },
    async () => {
      soltar()
      await expect(dialogo.getByText('Los predios no colindan')).toBeVisible()
    },
  )
})
