import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// #914 (RF-CTA-14): el Administrador atiende las solicitudes de baja de cuentas. API simulada.

const sesionAdm = (page: Page) =>
  page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )

async function simular(page: Page, pendientes: unknown[]) {
  await sesionAdm(page)
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route('**/api/v1/usuarios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/usuarios/reactivaciones**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  const decisiones: { ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/usuarios/solicitudes-baja**', (r) => {
    const q = r.request()
    if (q.method() === 'GET') return r.fulfill({ json: { elementos: pendientes, total: pendientes.length } })
    decisiones.push({ ruta: new URL(q.url()).pathname, cuerpo: q.postDataJSON() })
    pendientes.shift()
    return r.fulfill({ status: 204 })
  })
  return decisiones
}

const ana = { id: 3, usuario: 7, nombre: 'Ana Pérez', correo: 'ana@correo.mx', rol: 'CIU', motivo: 'Ya no uso el catastro', pedida_en: '2026-12-10T15:00:00Z' }
const notaria = { id: 4, usuario: 9, nombre: 'Notaría 12', correo: 'n12@correo.mx', rol: 'MOR', motivo: 'Cerramos la notaría', pedida_en: '2026-12-11T15:00:00Z' }

test('#914 · el Administrador acepta una solicitud de baja con motivo', async ({ page }) => {
  const decisiones = await simular(page, [ana, notaria])
  await page.goto('/personal/usuarios')
  const panel = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Solicitudes de baja (2)' }) })
  await expect(panel.getByText('Ya no uso el catastro')).toBeVisible()
  await expect(panel.getByText('Cerramos la notaría')).toBeVisible()
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])

  await panel.getByRole('button', { name: 'Aceptar', exact: true }).first().click()
  const dialogo = page.getByRole('dialog', { name: 'Aceptar la baja de Ana Pérez' })
  await dialogo.getByLabel('Motivo').fill('Sin trámites abiertos')
  await dialogo.getByRole('button', { name: 'Aceptar baja' }).click()
  await expect(dialogo).toBeHidden()
  await expect(page.getByText('Cuenta dada de baja').first()).toBeVisible()
  expect(decisiones).toEqual([{ ruta: '/api/v1/usuarios/solicitudes-baja/3/decision', cuerpo: { aprobar: true, motivo: 'Sin trámites abiertos' } }])
  await expect(page.getByRole('heading', { name: 'Solicitudes de baja (1)' })).toBeVisible()
})

test('#914 · el Administrador rechaza una solicitud de baja y el motivo es obligatorio', async ({ page }) => {
  const decisiones = await simular(page, [ana])
  await page.goto('/personal/usuarios')
  const panel = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Solicitudes de baja (1)' }) })
  await panel.getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Rechazar la solicitud de Ana Pérez' })
  await dialogo.getByLabel('Motivo').fill('no')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(dialogo).toBeVisible()
  expect(decisiones).toEqual([])
  await dialogo.getByLabel('Motivo').fill('Tienes un convenio de pago vigente')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(dialogo).toBeHidden()
  expect(decisiones).toEqual([{ ruta: '/api/v1/usuarios/solicitudes-baja/3/decision', cuerpo: { aprobar: false, motivo: 'Tienes un convenio de pago vigente' } }])
  await expect(panel).toHaveCount(0)
})

test('#914 · sin solicitudes de baja no hay panel', async ({ page }) => {
  await simular(page, [])
  await page.goto('/personal/usuarios')
  await expect(page.getByRole('heading', { name: /Solicitudes de baja/ })).toHaveCount(0)
})
