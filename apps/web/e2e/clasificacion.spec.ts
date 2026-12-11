import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const gestor = { rol: 'GES', nombre: 'Demo Gestor', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['movimiento:abrir:exento'] }
const director = { rol: 'DIR', nombre: 'Demo Director', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['movimiento:autorizar:exento'] }
const CLAVE = '0104000010100100700001'
const propuesta = (extra: object = {}) => ({
  id: 7,
  predio: '01a1d405-582f-7a5c-aa4b-0cc1dec0070d',
  clave: CLAVE,
  anterior: 'privado',
  nueva: 'institucion',
  motivo: 'Es la primaria federal de la colonia',
  estado: 'por_autorizar',
  motivo_decision: null,
  mia: false,
  propuesta_en: '2026-12-09T10:00:00-06:00',
  ...extra,
})

async function simular(page: Page, sesion: object, lista: () => object[], retraso: Promise<void> = Promise.resolve()) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/ordenes-trabajo', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/clasificaciones', async (r) => {
    await retraso
    await r.fulfill({ json: lista() })
  })
}

test('EVE-11 · RF-MOV-06 · el Gestor propone cambiar la clasificación de un predio por su clave', async ({ page }) => {
  let enviada: unknown = null
  await simular(page, gestor, () => (enviada ? [propuesta({ mia: true })] : []))
  await page.route('**/api/v1/predios?*', (r) =>
    r.fulfill({ json: { total: 1, elementos: [{ uuid: propuesta().predio, clave: CLAVE, estado: 'activo', uso: 'habitacional', titular: null, colonia: null, calle_frente: null, numero_postal: null }] } }),
  )
  await page.route(`**/api/v1/predios/${propuesta().predio}`, (r) =>
    r.fulfill({
      json: {
        uuid: propuesta().predio, clave: CLAVE, tipo_registro: 'privado', titular: 'GARCÍA LÓPEZ ANA', estado: 'activo', exento: false, al_corriente: true,
        saldo_predial: '0.00', superficie_m2: '200.00', tipo_predio: 'urbano', uso: 'habitacional', valor_autorizado: true,
      },
    }),
  )
  await page.route('**/api/v1/predios/*/clasificacion', (r) => {
    enviada = r.request().postDataJSON()
    return r.fulfill({ status: 201, json: propuesta({ mia: true }) })
  })
  await page.goto('/personal/ordenes')
  await expect(page.getByText('No hay cambios de clasificación.')).toBeVisible()
  await page.getByRole('button', { name: 'Cambiar clasificación' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Cambiar la clasificación de un predio' })

  // Una clave que no existe se marca en su campo.
  await dialogo.getByLabel('Clave catastral').fill('0104000010100100799999')
  await dialogo.getByRole('combobox', { name: 'Nueva clasificación' }).click()
  await page.getByRole('option', { name: 'Institución' }).click()
  await dialogo.getByLabel('Motivo').fill('Es la primaria federal de la colonia')
  await dialogo.getByRole('button', { name: 'Proponer' }).click()
  await expect(dialogo.getByText('No hay un predio activo con esa clave')).toBeVisible()
  expect(enviada).toBeNull()

  // #696: con la clave completa se ve la clasificación de hoy y el titular antes de proponer.
  await dialogo.getByLabel('Clave catastral').fill(CLAVE)
  await expect(dialogo.getByRole('status')).toHaveText('Hoy: Privado · Titular: GARCÍA LÓPEZ ANA')
  await dialogo.getByRole('button', { name: 'Proponer' }).click()
  await expect(dialogo).toBeHidden()
  expect(enviada).toEqual({ tipo_registro: 'institucion', motivo: 'Es la primaria federal de la colonia' })
  const fila = page.getByRole('row').filter({ hasText: 'Privado → Institución' })
  await expect(fila.getByText('Por autorizar')).toBeVisible()
  await expect(fila.getByRole('button', { name: 'Aprobar' })).toHaveCount(0) // el Gestor no decide
})

test('EVE-11 · el Director aprueba o rechaza, y la lista no brinca al cargar', async ({ page }) => {
  let soltar!: () => void
  const retraso = new Promise<void>((r) => (soltar = r))
  let actual = [propuesta(), propuesta({ id: 8, clave: '0104000010100100700002', nueva: 'ejido' })]
  const decisiones: unknown[] = []
  await simular(page, director, () => actual, retraso)
  await page.route('**/api/v1/predios/clasificaciones/*/decision', (r) => {
    const id = Number(r.request().url().split('/').at(-2))
    const cuerpo = r.request().postDataJSON() as { decision: string; motivo: string | null }
    decisiones.push({ id, ...cuerpo })
    actual = actual.map((p) =>
      (p as { id: number }).id === id ? propuesta({ id, estado: cuerpo.decision === 'aprueba' ? 'aprobada' : 'rechazada', motivo_decision: cuerpo.motivo }) : p,
    )
    return r.fulfill({ json: actual.find((p) => (p as { id: number }).id === id) })
  })
  await page.goto('/personal/ordenes')
  const titulo = page.getByRole('heading', { name: 'Cambios de clasificación' })
  await expect(titulo).toBeVisible()
  await sinBrincos(page, { titulo }, async () => {
    soltar()
    await expect(page.getByRole('row').filter({ hasText: 'Privado → Institución' })).toBeVisible()
  })
  await expect(page.getByRole('button', { name: 'Cambiar clasificación' })).toHaveCount(0) // el Director no propone

  await page.getByRole('row').filter({ hasText: 'Privado → Institución' }).getByRole('button', { name: 'Aprobar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Aprobar' }).click()
  await expect(page.getByRole('row').filter({ hasText: 'Privado → Institución' }).getByText('Aprobada')).toBeVisible()

  await page.getByRole('row').filter({ hasText: 'Privado → Ejido' }).getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(dialogo.getByText(/al menos 5 caracteres/)).toBeVisible()
  await dialogo.getByLabel('Motivo').fill('Falta el decreto del ejido')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(page.getByText('Director: Falta el decreto del ejido')).toBeVisible()
  expect(decisiones).toEqual([
    { id: 7, decision: 'aprueba', motivo: null },
    { id: 8, decision: 'rechaza', motivo: 'Falta el decreto del ejido' },
  ])
})
