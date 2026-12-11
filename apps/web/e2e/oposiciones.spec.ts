import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

// #639 (RF-MOV-02, RF-MOV-09): el Director ve cada oposición y resuelve una por una. API simulada.
const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'movimiento:autorizar:todos', 'controversia:resolver:todos'] }
const oposicion = (id: number, extra: object = {}) => ({
  id,
  opuesta_por: id === 7 ? 'ANA LÓPEZ' : 'LUIS PÉREZ',
  motivo: id === 7 ? 'Nunca vendí este predio' : 'El terreno invade el mío',
  opuesta_en: '2026-12-10T16:00:00Z',
  a_favor: null, motivo_resolucion: null, espera: null, espera_motivo: null, espera_hasta: null,
  ...extra,
})
const orden = (oposiciones: object[]) => ({
  id: 42, estado: 'por_autorizar', tipo: 'cambio_propietario', tramite_folio: 'CAT-2026-000639', titular: 'COMPRADOR', colonia: null,
  abierta_en: '2026-12-10T09:00:00Z', editor: null, abierta_por: 3, editor_id: null, observaciones: null, domicilio: null, caja_colonia: null,
  predios: [], lotes: [], validacion: null,
  oposicion: { plazo: '2027-01-04', plazo_vencido: false, oposiciones },
})

test('#639 · el Director resuelve una oposición y la otra sigue pendiente', async ({ page }) => {
  let actual = orden([oposicion(7), oposicion(8)])
  let cuerpo: unknown
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/ordenes-trabajo/42', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/ordenes-trabajo/42/controversia', (r) => {
    cuerpo = r.request().postDataJSON()
    actual = orden([oposicion(7, { a_favor: 'comprador', motivo_resolucion: 'La escritura está inscrita' }), oposicion(8)])
    return r.fulfill({ json: actual })
  })
  await page.goto('/personal/ordenes/42')

  await expect(page.getByText('Hay 2 oposiciones sin resolver: no se puede autorizar todavía.')).toBeVisible({ timeout: 15_000 })
  const ana = page.getByRole('group', { name: 'Oposición de ANA LÓPEZ' })
  const luis = page.getByRole('group', { name: 'Oposición de LUIS PÉREZ' })
  await expect(luis.getByText('El terreno invade el mío')).toBeVisible()
  const { violations } = await new AxeBuilder({ page }).include('section[aria-labelledby=oposicion]').analyze()
  expect(violations).toEqual([])

  await ana.getByRole('button', { name: 'A favor del comprador' }).click()
  await page.getByRole('dialog').getByLabel('Motivo').fill('La escritura está inscrita')
  await page.getByRole('dialog').getByRole('button', { name: 'Resolver' }).click()
  await expect(page.getByText('Hay una oposición sin resolver: no se puede autorizar todavía.')).toBeVisible()
  expect(cuerpo).toEqual({ a_favor: 'comprador', motivo: 'La escritura está inscrita', oposicion_id: 7 })
  await expect(ana.getByText('Resuelta a favor del comprador: La escritura está inscrita')).toBeVisible()
  await expect(ana.getByRole('button')).toHaveCount(0)
  await expect(luis.getByRole('button', { name: 'A favor del comprador' })).toBeVisible()
})
