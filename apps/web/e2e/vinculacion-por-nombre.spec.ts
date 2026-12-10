import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// EVE-8 (RF-VIN-05): el Gestor decide los predios que solo coinciden por nombre. API simulada (page.route).

const gestor = { rol: 'GES', nombre: 'Demo Gestor', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['identidad:validar:todos'] }
const solicitud = (extra: object = {}) => ({
  id: 3,
  estado: 'pendiente',
  colonia: 'Centro',
  tipo_predio: 'urbano',
  termina_en: '0001',
  creada_en: '2026-12-10T10:00:00-06:00',
  motivo: null,
  predio: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d',
  clave: '0104000010100100700001',
  cuenta_nombre: 'Juan Pérez López',
  cuenta_curp: 'PELJ800101HVZRPN09',
  cuenta_correo: 'juan@correo.mx',
  dueno_nombre: 'JUAN PEREZ LOPEZ',
  dueno_curp: 'PELJ800101HVZRPN01',
  ...extra,
})

test('EVE-8 · el Gestor compara a las dos personas, aprueba o rechaza con motivo, y la tabla no brinca', async ({ page }) => {
  let soltar!: () => void
  const retraso = new Promise<void>((r) => (soltar = r))
  let actual = [solicitud(), solicitud({ id: 4, clave: '0104000010100100700002', cuenta_nombre: 'Juan Pérez Lara' })]
  const decisiones: unknown[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/ordenes-trabajo', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/vinculaciones', async (r) => {
    await retraso
    await r.fulfill({ json: actual })
  })
  await page.route('**/api/v1/predios/vinculaciones/*/decision', (r) => {
    const id = Number(r.request().url().split('/').at(-2))
    const cuerpo = r.request().postDataJSON() as { decision: string; motivo: string | null }
    decisiones.push({ id, ...cuerpo })
    actual = actual.map((s) => (s.id === id ? { ...s, estado: cuerpo.decision === 'aprueba' ? 'aprobada' : 'rechazada', motivo: cuerpo.motivo } : s))
    return r.fulfill({ json: actual.find((s) => s.id === id) })
  })
  await page.goto('/personal/ordenes')
  const titulo = page.getByRole('heading', { name: 'Vinculaciones por nombre' })
  await expect(titulo).toBeVisible()
  await sinBrincos(page, { titulo }, async () => {
    soltar()
    await expect(page.getByRole('row').filter({ hasText: 'Juan Pérez López' })).toBeVisible()
  })
  const fila = page.getByRole('row').filter({ hasText: 'Juan Pérez López' })
  await expect(fila.getByText('PELJ800101HVZRPN01')).toBeVisible()
  await expect(fila.getByText('juan@correo.mx')).toBeVisible()

  await fila.getByRole('button', { name: 'Aprobar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Aprobar' }).click()
  await expect(fila.getByText('Aprobada')).toBeVisible()
  await expect(fila.getByRole('button', { name: 'Aprobar' })).toHaveCount(0)

  const otra = page.getByRole('row').filter({ hasText: 'Juan Pérez Lara' })
  await otra.getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByRole('textbox').fill('La INE no corresponde al dueño')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(otra.getByText('Rechazada')).toBeVisible()
  await expect(otra.getByText('La INE no corresponde al dueño')).toBeVisible()
  expect(decisiones).toEqual([
    { id: 3, decision: 'aprueba', motivo: null },
    { id: 4, decision: 'rechaza', motivo: 'La INE no corresponde al dueño' },
  ])
})
