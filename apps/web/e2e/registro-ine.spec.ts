import { expect, test, type Page } from '@playwright/test'

import { cuentaCreada, elegirIne, simularIne } from './registro-ine'

// #966: el registro pide la INE antes de crear la cuenta y la sube con el token que devuelve el registro. API simulada.

async function llenarFisica(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/registro')
  await page.getByLabel('Nombre(s)', { exact: true }).fill('Ana')
  await page.getByLabel('Primer Apellido').fill('Pérez')
  await page.getByLabel('CURP (18 car.)', { exact: true }).fill('PEGA900101MVZRRN09')
  await page.getByLabel('Correo Electrónico').fill('ana@correo.mx')
  await page.getByLabel('Celular (10 dígitos)').fill('9211234567')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true }).fill('Catastro2026!')
  await page.getByLabel('Confirmar contraseña', { exact: true }).fill('Catastro2026!')
}

test('#966 · sin la INE el registro no se envía', async ({ page }) => {
  let registros = 0
  await page.route('**/api/v1/cuentas', (r) => {
    registros += 1
    return r.fulfill({ status: 201, json: cuentaCreada() })
  })
  await llenarFisica(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByText('Sube tu INE')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toHaveCount(0)
  expect(registros).toBe(0)
})

test('#966 · con la INE crea la cuenta, sube la INE con el token y queda en revisión', async ({ page }) => {
  const orden: string[] = []
  await page.route('**/api/v1/cuentas', (r) => {
    orden.push('registro')
    return r.fulfill({ status: 201, json: cuentaCreada() })
  })
  let envio = ''
  await page.route('**/api/v1/cuentas/registro/ine', (r) => {
    orden.push('ine')
    envio = r.request().postDataBuffer()?.toString('latin1') ?? ''
    return r.fulfill({ status: 204 })
  })
  await llenarFisica(page)
  await elegirIne(page)
  await expect(page.getByRole('button', { name: /Cambiar INE/ })).toBeVisible()
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()

  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  await expect(page.getByText('Recibimos tu INE: el Gestor la revisa para validar tu identidad.', { exact: false })).toBeVisible()
  await expect(page.getByRole('list', { name: 'Avisos del registro' })).toHaveCount(0)
  expect(orden).toEqual(['registro', 'ine'])
  expect(envio).toContain('token-ine')
  expect(envio).toContain('%PDF-1.4 ine')
})

test('#966 · la persona moral sube la INE del representante y sigue con sus otros documentos', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.route('**/api/v1/cuentas', (r) => r.fulfill({ status: 201, json: cuentaCreada() }))
  await simularIne(page)
  await page.goto('/registro')
  await page.getByRole('tab', { name: 'Persona Moral' }).click()
  await page.getByLabel('Razón Social').fill('Inmobiliaria del Golfo S.A. de C.V.')
  await page.getByLabel('RFC de la empresa (12 car.)').fill('IGO890101AB1')
  await page.getByLabel('Nombre(s) del representante').fill('Roberto')
  await page.getByLabel('Primer Apellido').first().fill('Hernández')
  await page.getByLabel('CURP del representante (18 car.)').fill('LOOA531113HTCPBN07')
  await page.getByLabel('Correo Electrónico').fill('contacto@empresa.com')
  await page.getByLabel('Celular (10 dígitos)').fill('9211234568')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true }).fill('Catastro2026!')
  await page.getByLabel('Confirmar contraseña', { exact: true }).fill('Catastro2026!')
  await expect(page.locator('label', { hasText: 'INE del representante legal' })).toBeVisible()
  await elegirIne(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()

  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  await expect(page.getByText('Recibimos la INE del representante.', { exact: false })).toBeVisible()
  await expect(page.getByText('sube el acta constitutiva, el poder y la constancia', { exact: false })).toBeVisible()
})

test('#966 · si la INE no se guarda, la cuenta queda creada y dice que la suba en «Mi identidad»', async ({ page }) => {
  await page.route('**/api/v1/cuentas', (r) => r.fulfill({ status: 201, json: cuentaCreada() }))
  await simularIne(page, 500)
  await llenarFisica(page)
  await elegirIne(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()

  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  const avisos = page.getByRole('list', { name: 'Avisos del registro' })
  await expect(avisos.getByText('No pudimos guardar tu INE. Al iniciar sesión, súbela en «Mi identidad».')).toBeVisible()
  await expect(page.getByText('Recibimos tu INE', { exact: false })).toHaveCount(0)
})
