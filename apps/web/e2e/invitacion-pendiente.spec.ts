import { expect, test } from '@playwright/test'

// #869: el personal recién invitado sale «Invitación pendiente» y el Administrador le reenvía el enlace. API simulada.
test('#869 · la ficha muestra la invitación pendiente, el celular, y reenvía la invitación', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  let pendiente = true
  let reenvios = 0
  await page.route('**/api/v1/usuarios/9**', (r) => {
    const q = r.request()
    if (q.method() === 'POST' && new URL(q.url()).pathname === '/api/v1/usuarios/9/invitacion') {
      reenvios += 1
      return r.fulfill({ status: 204 })
    }
    if (q.method() !== 'GET') return r.fulfill({ status: 204 })
    return r.fulfill({
      json: {
        usuario: {
          correo: 'nuevo@coatzacoalcos.gob.mx', creado_en: '2026-12-01T10:00:00Z', estado: 'activo', id: 9, nombre: 'Nuevo Gestor',
          rol: { clave: 'GES', nombre: 'Gestor' }, tiene_totp: false, tiene_efirma: false, ultimo_acceso: null,
        },
        celular: '9211234567', celular_verificado: false, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: 0, permisos: [],
        invitacion_pendiente: pendiente, invitacion_vence: null,
      },
    })
  })
  await page.goto('/personal/usuarios/9')
  await expect(page.getByRole('heading', { name: 'Nuevo Gestor' })).toBeVisible()
  await expect(page.getByText('Invitación pendiente')).toBeVisible()
  await expect(page.getByText('9211234567 · sin verificar')).toBeVisible()
  await expect(page.getByText('El enlace ya venció; reenvíala')).toBeVisible()

  pendiente = false
  await page.getByRole('button', { name: 'Reenviar invitación' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Reenviar' }).click()
  await expect(page.getByText('Invitación reenviada')).toBeVisible()
  expect(reenvios).toBe(1)
  await expect(page.getByRole('button', { name: 'Reenviar invitación' })).toHaveCount(0)
  await expect(page.getByText('Invitación pendiente')).toHaveCount(0)
})
