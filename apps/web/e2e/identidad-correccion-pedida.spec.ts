import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

// #1091: con la corrección ya pedida, «Pedir corrección» queda deshabilitado hasta que la persona suba lo corregido;
// «Validar» y «Rechazar» siguen. API simulada.
const resumen = {
  usuario_id: 7, tipo_persona: 'fisica', nombre: 'ANA RUIZ', identificador: 'RUAA900101MVZZZN09', correo: 'ana@correo.mx',
  enviada_en: '2026-12-10T18:00:00Z', decidio: 'Demo GES', decidida_en: '2026-12-10T19:00:00Z',
}
const detalle = (estado: string) => ({
  resumen: { ...resumen, estado }, representante: null, en_padron: null, renapo: 'coincide', cuenta_previa: false,
  motivo: estado === 'observada' ? 'La INE no se lee' : null, revision: 3,
  documentos: [{ clave: 'INE', nombre: 'INE', subido_en: '2026-12-10T17:59:00Z' }],
})

for (const [estado, deshabilitado] of [['observada', true], ['por_revisar', false]] as const) {
  test(`#1091 · en «${estado}», «Pedir corrección» ${deshabilitado ? 'espera a la persona' : 'se puede usar'}`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) =>
      r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['identidad:validar:todos'] } }),
    )
    await page.route(/\/api\/v1\/identidades(\?.*)?$/, (r) => r.fulfill({ json: [{ ...resumen, estado }] }))
    await page.route('**/api/v1/identidades/7', (r) => r.fulfill({ json: detalle(estado) }))

    await page.goto('/personal/identidades?cuenta=7')
    const pedir = page.getByRole('button', { name: 'Pedir corrección' })
    const aviso = page.getByRole('status').filter({ hasText: 'Ya pediste corrección.' })
    await expect(page.getByRole('button', { name: 'Validar', exact: true })).toBeEnabled()
    await expect(page.getByRole('button', { name: 'Rechazar' })).toBeEnabled()
    if (deshabilitado) {
      await expect(pedir).toBeDisabled()
      await expect(aviso).toBeVisible()
      await expect(pedir).toHaveAccessibleDescription(/se habilita cuando la persona suba sus documentos corregidos/)
      const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
      expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
    } else {
      await expect(pedir).toBeEnabled()
      await expect(aviso).toHaveCount(0)
    }
  })
}
