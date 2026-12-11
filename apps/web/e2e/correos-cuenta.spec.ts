import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

// #598: el Administrador ve los correos de una cuenta y sus enlaces, sin el contenido. API simulada.
test('#598 · la ficha de un usuario muestra sus correos, los intentos de registro y sus enlaces', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route('**/api/v1/usuarios/7**', (r) => {
    if (new URL(r.request().url()).pathname.endsWith('/correos')) {
      return r.fulfill({
        json: {
          correos: [
            { id: 30, asunto: 'Ya tienes una cuenta · Catastro de Coatzacoalcos', tipo: 'intento_registro', enviado_en: '2026-12-10T18:00:00Z', estado: 'terminado', terminado_en: '2026-12-10T18:00:05Z', error: null },
            { id: 20, asunto: 'Ya tienes una cuenta · Catastro de Coatzacoalcos', tipo: 'intento_registro', enviado_en: '2026-12-09T18:00:00Z', estado: 'terminado', terminado_en: null, error: null },
            { id: 10, asunto: 'Verifica tu correo · Catastro de Coatzacoalcos', tipo: 'verificacion', enviado_en: '2026-12-01T10:00:00Z', estado: 'fallido', terminado_en: null, error: 'Resend 422' },
          ],
          enlaces: [{ proposito: 'verificar_correo', expira: '2026-12-02T10:00:00Z', usado_en: '2026-12-01T10:05:00Z', estado: 'usado' }],
        },
      })
    }
    return r.fulfill({
      json: {
        usuario: {
          correo: 'ana@correo.mx', creado_en: '2026-12-01T10:00:00Z', estado: 'activo', id: 7, nombre: 'Ana Pérez',
          rol: { clave: 'CIU', nombre: 'Ciudadano' }, tiene_totp: false, tiene_efirma: false, ultimo_acceso: null,
        },
        celular_verificado: true, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: 0, permisos: [],
      },
    })
  })

  await page.goto('/personal/usuarios/7')
  const correos = page.getByRole('table', { name: 'Correos enviados' })
  await expect(correos.getByRole('row')).toHaveCount(4)
  await expect(page.getByRole('status').filter({ hasText: 'Alguien intentó crear otra cuenta con este correo 2 veces.' })).toBeVisible()
  const verificacion = correos.getByRole('row').filter({ hasText: 'Verifica tu correo' })
  await expect(verificacion.getByText('Verificación')).toBeVisible()
  await expect(verificacion.getByText('No se envió')).toBeVisible()
  await expect(correos.getByText('· Catastro de Coatzacoalcos')).toHaveCount(0)
  const enlaces = page.getByRole('table', { name: 'Enlaces de un solo uso' })
  await expect(enlaces.getByRole('row').filter({ hasText: 'Verificar el correo' }).getByText('Usado')).toBeVisible()

  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
})
