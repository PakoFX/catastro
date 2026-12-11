import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

// #763: una identidad rechazada por error se reabre. El Gestor ya no ve «Rechazar», sí «Pedir corrección» y «Validar»,
// y el motivo viaja con la decisión. API simulada.
const resumen = {
  usuario_id: 7, tipo_persona: 'fisica', nombre: 'ANA RUIZ', identificador: 'RUAA900101MVZZZN09', correo: 'ana@correo.mx',
  enviada_en: '2026-12-10T18:00:00Z',
}
const detalle = (estado: string, motivo: string, revision: number) => ({
  resumen: { ...resumen, estado }, representante: null, en_padron: null, renapo: 'coincide', cuenta_previa: false, motivo, revision,
  documentos: [{ clave: 'INE', nombre: 'INE', subido_en: '2026-12-10T17:59:00Z' }],
})

test('#763 · el Gestor reabre una identidad rechazada pidiendo corrección, con motivo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['identidad:validar:todos'] } }),
  )
  let pedido: unknown
  await page.route(/\/api\/v1\/identidades(\?.*)?$/, (r) => r.fulfill({ json: [{ ...resumen, estado: pedido ? 'observada' : 'rechazada', decidio: 'Demo GES', decidida_en: '2026-12-10T18:00:00Z' }] }))
  await page.route('**/api/v1/identidades/7', (r) => r.fulfill({ json: detalle('rechazada', 'La INE es de otra persona', 4) }))
  await page.route('**/api/v1/identidades/7/decision', (r) => {
    pedido = r.request().postDataJSON()
    return r.fulfill({ json: detalle('observada', 'Se rechazó por error; sube tu INE otra vez', 5) })
  })

  await page.goto('/personal/identidades?cuenta=7')
  await expect(page.getByRole('status').filter({ hasText: 'Esta solicitud fue rechazada. Si fue un error, puedes reabrirla' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Rechazar' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Validar', exact: true })).toBeVisible()
  // #721: la tarjeta dice quién decidió la última vez y cuándo.
  await expect(page.getByText(/^Rechazó Demo GES · 10 dic/)).toBeVisible()
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])

  await page.getByRole('button', { name: 'Pedir corrección' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('Se rechazó por error; sube tu INE otra vez')
  await dialogo.getByRole('button', { name: 'Pedir corrección' }).click()

  await expect(dialogo).toBeHidden()
  await expect(page.getByText(/^Pidió corrección Demo GES · 10 dic/)).toBeVisible()
  expect(pedido).toEqual({ decision: 'observa', motivo: 'Se rechazó por error; sube tu INE otra vez', revision: 4 })
  await expect(page.getByText('Se rechazó por error; sube tu INE otra vez')).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'Esta solicitud fue rechazada' })).toHaveCount(0)
})
