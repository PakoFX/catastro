import { expect, test, type Page } from '@playwright/test'

// MIG-5 (#237): el Administrador edita los datos y da de baja una cuenta desde su ficha. API simulada.
const usuario = (estado: string) => ({
  correo: 'gema@demo.catastro.example',
  creado_en: '2026-11-01T10:00:00Z',
  estado,
  id: 7,
  nombre: 'Gema Gestora',
  rol: { clave: 'GES', nombre: 'Gestor' },
  tiene_totp: true,
  tiene_efirma: false,
  ultimo_acceso: null,
})

async function preparar(page: Page) {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  let estado = 'activo'
  const pedidos: { metodo: string; ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/usuarios/7**', (r) => {
    const q = r.request()
    const ruta = new URL(q.url()).pathname
    if (q.method() === 'GET') {
      return r.fulfill({
        json: { usuario: usuario(estado), celular_verificado: true, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: pedidos.some((p) => p.ruta.endsWith('/sesiones')) ? 0 : 1, permisos: [] },
      })
    }
    pedidos.push({ metodo: q.method(), ruta, cuerpo: q.postDataJSON() })
    if (ruta.endsWith('/baja')) estado = 'baja'
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/usuarios/7')
  await expect(page.getByRole('heading', { name: 'Gema Gestora' })).toBeVisible()
  return pedidos
}

test('MIG-5 · editar datos manda solo lo que cambió y valida el nombre completo', async ({ page }) => {
  const pedidos = await preparar(page)
  await page.getByRole('button', { name: 'Editar datos' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Editar datos' })
  await dialogo.getByLabel('Nombre(s)').fill('Gema')
  await dialogo.getByRole('button', { name: 'Guardar' }).click()
  await expect(dialogo.getByText('Escribe el primer apellido')).toBeVisible()
  expect(pedidos).toHaveLength(0)
  await dialogo.getByLabel('Nombre(s)').fill('')
  await dialogo.getByLabel('Celular').fill('229 555 0101')
  await dialogo.getByRole('button', { name: 'Guardar' }).click()
  await expect(dialogo).toBeHidden()
  expect(pedidos).toEqual([{ metodo: 'PATCH', ruta: '/api/v1/usuarios/7', cuerpo: { celular: '229 555 0101' } }])
})

test('#703 · el Administrador genera la llave de firma de un Director que no la tiene', async ({ page }) => {
  let llave = false
  let pedidos = 0
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] } }),
  )
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route('**/api/v1/usuarios/7**', (r) => {
    if (r.request().method() !== 'GET') {
      pedidos += new URL(r.request().url()).pathname.endsWith('/llave-firma') ? 1 : 0
      llave = true
      return r.fulfill({ status: 204 })
    }
    return r.fulfill({
      json: {
        usuario: { ...usuario('verificada'), rol: { clave: 'DIR', nombre: 'Director' } },
        celular_verificado: true, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: 1, permisos: [], tiene_llave_firma: llave,
      },
    })
  })
  await page.goto('/personal/usuarios/7')
  await expect(page.getByText('Sin generar')).toBeVisible()
  await page.getByRole('button', { name: 'Generar llave de firma' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Generar' }).click()
  await expect(page.getByText('Vigente')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Generar llave de firma' })).toHaveCount(0)
  expect(pedidos).toBe(1)
})

test('MIG-5 · dar de baja pide motivo y deja la ficha sin acciones', async ({ page }) => {
  const pedidos = await preparar(page)
  await page.getByRole('button', { name: 'Dar de baja' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Dar de baja la cuenta' })
  await dialogo.getByLabel('Motivo').fill('Dejó de laborar en Catastro')
  await dialogo.getByRole('button', { name: 'Dar de baja' }).click()
  await expect(dialogo).toBeHidden()
  expect(pedidos).toEqual([{ metodo: 'POST', ruta: '/api/v1/usuarios/7/baja', cuerpo: { motivo: 'Dejó de laborar en Catastro' } }])
  await expect(page.getByText('La cuenta está dada de baja')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Bloquear cuenta' })).toHaveCount(0)
})

test('#769 · «Cerrar sesiones» las cierra sin bloquear la cuenta', async ({ page }) => {
  const pedidos = await preparar(page)
  await page.getByRole('button', { name: 'Cerrar sesiones' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Cerrar sus sesiones' })
  await dialogo.getByRole('button', { name: 'Cerrar sesiones' }).click()
  await expect(dialogo).toBeHidden()
  expect(pedidos).toEqual([{ metodo: 'DELETE', ruta: '/api/v1/usuarios/7/sesiones', cuerpo: null }])
  await expect(page.getByText('Sesiones cerradas')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cerrar sesiones' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Bloquear cuenta' })).toBeVisible()
})
