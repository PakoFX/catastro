import { expect, test, type Page } from '@playwright/test'

// #869 (RF-ADM-01): el personal invitado que no ha elegido su contraseña sale con su invitación pendiente, y el
// Administrador se la reenvía. API simulada.
const usuario = {
  correo: 'nuevo@coatzacoalcos.gob.mx',
  creado_en: '2026-12-10T10:00:00Z',
  estado: 'activo',
  id: 8,
  nombre: 'Néstor Nuevo',
  rol: { clave: 'GES', nombre: 'Gestor' },
  tiene_totp: false,
  tiene_efirma: false,
  ultimo_acceso: null,
}

async function preparar(page: Page, invitacion_vence: string | null) {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  const pedidos: string[] = []
  let vence = invitacion_vence
  await page.route('**/api/v1/usuarios/8**', (r) => {
    const q = r.request()
    const ruta = new URL(q.url()).pathname
    if (q.method() === 'GET') {
      return r.fulfill({
        json: {
          usuario, celular: '+529211234567', celular_verificado: false, correo_verificado: true, intentos_fallidos: 0,
          sesiones_activas: 0, permisos: [], invitacion_vence: vence,
        },
      })
    }
    pedidos.push(`${q.method()} ${ruta}`)
    if (ruta.endsWith('/invitacion')) vence = '2099-01-01T12:00:00Z'
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/usuarios/8')
  await expect(page.getByRole('heading', { name: 'Néstor Nuevo' })).toBeVisible()
  return pedidos
}

test('#869 · el invitado sale «Invitación pendiente», con su celular, y no «Activo»', async ({ page }) => {
  await preparar(page, '2099-01-01T12:00:00Z')
  await expect(page.getByText('Invitación pendiente', { exact: true })).toBeVisible()
  await expect(page.getByText('Activo', { exact: true })).toHaveCount(0)
  await expect(page.getByText(/Pendiente: vence el/)).toBeVisible()
  await expect(page.getByText('921 123 4567 · sin verificar')).toBeVisible()
})

test('#869 · con la invitación vencida, el Administrador la reenvía', async ({ page }) => {
  const pedidos = await preparar(page, '2026-01-01T12:00:00Z')
  await expect(page.getByText('Invitación vencida', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Reenviar invitación' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Reenviar' }).click()
  await expect(page.getByText('Invitación reenviada')).toBeVisible()
  expect(pedidos).toEqual(['POST /api/v1/usuarios/8/invitacion'])
  await expect(page.getByText('Invitación pendiente', { exact: true })).toBeVisible()
})

test('#869 · quien ya eligió su contraseña sale «Activo» y no hay nada que reenviar', async ({ page }) => {
  await preparar(page, null)
  await expect(page.getByText('Activo', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Reenviar invitación' })).toHaveCount(0)
})
