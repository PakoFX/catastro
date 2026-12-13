import { expect, test } from '@playwright/test'

// #837: las cuentas que su dueño eliminó antes de #914 siguen viéndose así para el Administrador. API simulada.
// La solicitud de baja que la reemplazó está en solicitud-baja-ciudadano.spec.ts.
test('#837 · el Administrador ve que su dueño eliminó la cuenta y no la puede reactivar', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route('**/api/v1/usuarios/9**', (r) =>
    r.fulfill({
      json: {
        usuario: {
          correo: 'eliminada-9@cuentas.invalid',
          creado_en: '2026-11-01T10:00:00Z',
          estado: 'baja',
          id: 9,
          nombre: 'Ana Pérez',
          rol: { clave: 'CIU', nombre: 'Ciudadano' },
          tiene_totp: false,
          tiene_efirma: false,
          ultimo_acceso: null,
        },
        celular_verificado: false,
        correo_verificado: true,
        intentos_fallidos: 0,
        sesiones_activas: 0,
        permisos: [],
        eliminada_en: '2026-12-11T16:00:00Z',
      },
    }),
  )
  await page.goto('/personal/usuarios/9')
  await expect(page.getByRole('heading', { name: 'Ana Pérez' })).toBeVisible()
  await expect(page.getByText(/Su dueño eliminó esta cuenta el/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Reactivar cuenta' })).toHaveCount(0)
})
