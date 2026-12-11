import { expect, test, type Page } from '@playwright/test'

// #837: el ciudadano elimina su cuenta desde «Mi identidad», y el Administrador ve que la eliminó su dueño. API simulada.
const ciudadano = {
  rol: 'CIU',
  nombre: 'Demo Ciudadano',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const identidad = { probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [] }
const problema = (status: number, detail: string, campos?: Record<string, string>) => ({
  status,
  contentType: 'application/problem+json',
  json: { type: 'about:blank', status, title: 'No se pudo', detail, ...(campos ? { campos } : {}) },
})

async function simular(page: Page, respuestas: Parameters<typeof problema>[]) {
  const enviados: unknown[] = []
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) =>
    enviados.length > respuestas.length ? r.fulfill({ status: 401, json: { status: 401, title: 'Sin sesión' } }) : r.fulfill({ json: ciudadano }),
  )
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: identidad }))
  await page.route('**/api/v1/cuentas/actual/eliminacion', (r) => {
    enviados.push(r.request().postDataJSON())
    const siguiente = respuestas[enviados.length - 1]
    return siguiente ? r.fulfill(problema(...siguiente)) : r.fulfill({ status: 204 })
  })
  await page.goto('/identidad')
  return enviados
}

test('#837 · el ciudadano elimina su cuenta con su contraseña; antes ve por qué no se pudo', async ({ page }) => {
  const enviados = await simular(page, [
    [422, 'Revisa tu contraseña', { contrasena: 'La contraseña no es correcta' }],
    [409, 'Tienes trámites abiertos (CAT-2026-000123). Espera a que terminen o cancélalos antes de eliminar tu cuenta.'],
  ])
  await expect(page.getByText(/siguen en el padrón del municipio/)).toBeVisible()
  await page.getByRole('button', { name: 'Eliminar mi cuenta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Eliminar mi cuenta' })

  // Sin contraseña no se manda nada.
  await dialogo.getByRole('button', { name: 'Eliminar mi cuenta' }).click()
  await expect(dialogo.getByText('Escribe tu contraseña', { exact: true })).toBeVisible()
  expect(enviados).toHaveLength(0)

  await dialogo.getByLabel('Contraseña', { exact: true }).fill('otra-contrasena')
  await dialogo.getByRole('button', { name: 'Eliminar mi cuenta' }).click()
  await expect(dialogo.getByText('La contraseña no es correcta')).toBeVisible()

  await dialogo.getByLabel('Contraseña', { exact: true }).fill('una-contrasena-larga')
  await dialogo.getByRole('button', { name: 'Eliminar mi cuenta' }).click()
  await expect(dialogo.getByRole('alert')).toContainText('CAT-2026-000123')

  await dialogo.getByRole('button', { name: 'Eliminar mi cuenta' }).click()
  await expect(page.getByText('Eliminamos tu cuenta. Te mandamos un correo de confirmación.')).toBeVisible()
  await expect(page).toHaveURL(/\/$/)
  expect(enviados).toEqual([
    { contrasena: 'otra-contrasena' },
    { contrasena: 'una-contrasena-larga' },
    { contrasena: 'una-contrasena-larga' },
  ])
})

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
