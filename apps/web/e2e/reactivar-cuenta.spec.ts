import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// #592: una cuenta dada de baja pide que la reactiven y el Administrador decide. API simulada.

const sinSesion = (page: Page) => page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))

async function sinViolaciones(page: Page) {
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
}

test('#592 · la persona pide el enlace y luego deja su solicitud con el motivo', async ({ page }) => {
  await sinSesion(page)
  const pedidos: { ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/cuentas/reactivacion**', (r) => {
    const q = r.request()
    pedidos.push({ ruta: new URL(q.url()).pathname, cuerpo: q.postDataJSON() })
    return r.fulfill({ status: q.url().endsWith('/enlace') ? 202 : 204 })
  })

  await page.goto('/reactivar-cuenta')
  await expect(page.getByRole('heading', { level: 1, name: 'Reactiva tu cuenta' })).toBeVisible()
  await sinViolaciones(page)
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByRole('button', { name: 'Enviar enlace' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Revisa tu correo' })).toBeVisible()

  await page.goto('/reactivar-cuenta?token=abc123')
  await expect(page.getByRole('heading', { level: 1, name: 'Pide que reactiven tu cuenta' })).toBeVisible()
  await sinViolaciones(page)
  const motivo = page.getByLabel('¿Por qué quieres tu cuenta de vuelta?')
  await motivo.fill('porfa')
  await page.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(page.getByText('al menos 10 caracteres')).toBeVisible()
  await motivo.fill('Me dieron de baja por error y sigo teniendo mi predio')
  await page.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Recibimos tu solicitud' })).toBeVisible()

  expect(pedidos).toEqual([
    { ruta: '/api/v1/cuentas/reactivacion/enlace', cuerpo: { correo: 'ana@correo.mx' } },
    { ruta: '/api/v1/cuentas/reactivacion', cuerpo: { token: 'abc123', motivo: 'Me dieron de baja por error y sigo teniendo mi predio' } },
  ])
})

test('#592 · un enlace vencido se explica en el formulario', async ({ page }) => {
  await sinSesion(page)
  await page.route('**/api/v1/cuentas/reactivacion', (r) =>
    r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { type: 'validacion', status: 422, title: 'Datos inválidos', campos: { token: 'El enlace no es válido o ya venció' } },
    }),
  )
  await page.goto('/reactivar-cuenta?token=vencido')
  await page.getByLabel('¿Por qué quieres tu cuenta de vuelta?').fill('Quiero volver a usar mi cuenta')
  await page.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'El enlace no es válido o ya venció' })).toBeVisible()
})

test('#592 · al entrar con una cuenta dada de baja se ofrece pedir la reactivación', async ({ page }) => {
  await sinSesion(page)
  await page.route('**/api/v1/sesiones', (r) =>
    r.fulfill({ status: 403, contentType: 'application/problem+json', json: { type: 'prohibido', status: 403, title: 'Prohibido', detail: 'cuenta dada de baja' } }),
  )
  await page.goto('/ingreso')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByLabel('Contraseña', { exact: true }).fill('una-contrasena-larga')
  await page.getByRole('button', { name: 'Iniciar sesión' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'La administración dio de baja esta cuenta.' })).toBeVisible()
  await page.getByRole('link', { name: 'Pedir que reactiven mi cuenta' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Reactiva tu cuenta' })).toBeVisible()
})

const sesionAdm = (page: Page) =>
  page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )

test('#592 · el Administrador reactiva directo una cuenta dada de baja', async ({ page }) => {
  await sesionAdm(page)
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  let estado = 'baja'
  const pedidos: { ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/usuarios/7**', (r) => {
    const q = r.request()
    if (q.method() === 'GET') {
      return r.fulfill({
        json: {
          usuario: {
            correo: 'ana@correo.mx', creado_en: '2026-11-01T10:00:00Z', estado, id: 7, nombre: 'Ana Pérez',
            rol: { clave: 'CIU', nombre: 'Ciudadano' }, tiene_totp: false, tiene_efirma: false, ultimo_acceso: null,
          },
          celular_verificado: true, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: 0, permisos: [],
        },
      })
    }
    pedidos.push({ ruta: new URL(q.url()).pathname, cuerpo: q.postDataJSON() })
    estado = 'activo'
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/usuarios/7')
  await page.getByRole('button', { name: 'Reactivar cuenta' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Reactivar la cuenta' })
  await dialogo.getByLabel('Motivo').fill('Lo pidió en ventanilla con su INE')
  await dialogo.getByRole('button', { name: 'Reactivar' }).click()
  await expect(dialogo).toBeHidden()
  expect(pedidos).toEqual([{ ruta: '/api/v1/usuarios/7/reactivar', cuerpo: { motivo: 'Lo pidió en ventanilla con su INE' } }])
  await expect(page.getByRole('button', { name: 'Bloquear cuenta' })).toBeVisible()
})

test('#592 · el Administrador ve las solicitudes en Usuarios y las decide', async ({ page }) => {
  await sesionAdm(page)
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route('**/api/v1/usuarios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/usuarios/solicitudes-baja', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  let pendientes = [
    { id: 3, usuario: 7, nombre: 'Ana Pérez', correo: 'ana@correo.mx', rol: 'CIU', motivo: 'Me dieron de baja por error', pedida_en: '2026-12-10T15:00:00Z' },
  ]
  const decisiones: unknown[] = []
  await page.route('**/api/v1/usuarios/reactivaciones**', (r) => {
    const q = r.request()
    if (q.method() === 'GET') return r.fulfill({ json: { elementos: pendientes, total: pendientes.length } })
    decisiones.push(q.postDataJSON())
    pendientes = []
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/usuarios')
  const panel = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Solicitudes de reactivación (1)' }) })
  await expect(panel.getByText('Me dieron de baja por error')).toBeVisible()
  await sinViolaciones(page)
  await panel.getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Rechazar la solicitud de Ana Pérez' })
  await dialogo.getByLabel('Motivo').fill('La baja fue por uso indebido')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(dialogo).toBeHidden()
  expect(decisiones).toEqual([{ aprobar: false, motivo: 'La baja fue por uso indebido' }])
  await expect(panel).toHaveCount(0)
})
