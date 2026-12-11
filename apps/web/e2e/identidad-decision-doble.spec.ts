import { expect, test } from '@playwright/test'

// #678: dos Gestores sobre la misma identidad. Si el otro ya pidió corrección, la API responde 409 y la pantalla se
// recarga para mostrar lo que decidió. API simulada.
const resumen = {
  usuario_id: 7, tipo_persona: 'fisica', nombre: 'ANA RUIZ', identificador: 'RUAA900101MVZZZN09', correo: 'ana@correo.mx',
  enviada_en: '2026-12-10T18:00:00Z',
}
const detalle = (estado: string, motivo: string | null, revision: number) => ({
  resumen: { ...resumen, estado }, representante: null, en_padron: null, renapo: 'coincide', cuenta_previa: false, motivo, revision,
  documentos: [{ clave: 'INE', nombre: 'INE', subido_en: '2026-12-10T17:59:00Z' }],
})

test('#678 · si otro Gestor ya pidió corrección, «Validar» avisa y la pantalla muestra su decisión', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['identidad:validar:todos'] } }),
  )
  let decidio = false
  await page.route(/\/api\/v1\/identidades(\?.*)?$/, (r) => r.fulfill({ json: [{ ...resumen, estado: decidio ? 'observada' : 'por_revisar' }] }))
  await page.route('**/api/v1/identidades/7', (r) =>
    r.fulfill({ json: decidio ? detalle('observada', 'La INE no se lee', 9) : detalle('por_revisar', null, 8) }),
  )
  await page.route('**/api/v1/identidades/7/decision', (r) => {
    decidio = true // el otro Gestor ganó mientras esta pantalla seguía abierta
    return r.fulfill({
      status: 409,
      contentType: 'application/problem+json',
      json: { type: 'conflicto', title: 'Conflicto', status: 409, detail: 'Otro Gestor ya decidió sobre esta identidad; vuelve a revisarla' },
    })
  })

  await page.goto('/personal/identidades?cuenta=7')
  await expect(page.getByText('En revisión', { exact: true }).first()).toBeVisible()
  await page.getByRole('button', { name: 'Validar', exact: true }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('INE original en ventanilla')
  await dialogo.getByRole('button', { name: 'Validar', exact: true }).click()

  await expect(dialogo.getByText('Otro Gestor ya decidió sobre esta identidad; vuelve a revisarla')).toBeVisible()
  await dialogo.getByRole('button', { name: 'Cancelar' }).click()
  await expect(page.getByText('Corrige tus documentos', { exact: true }).first()).toBeVisible()
  await expect(page.getByText('La INE no se lee')).toBeVisible()
})
