import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// #606: el registro dice en su pantalla si el correo, la CURP, el celular o el RFC ya tienen cuenta. API simulada.

async function llenar(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/registro')
  await page.getByLabel('Nombre(s)', { exact: true }).fill('Ana')
  await page.getByLabel('Primer Apellido').first().fill('Pérez')
  await page.getByLabel('CURP (18 car.)').fill('PEPA900101MVZRRN09')
  await page.getByLabel('Correo Electrónico').fill('ana@correo.mx')
  await page.getByLabel('Celular (10 dígitos)').fill('2291234567')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)').fill('Catastro2026!')
  await page.getByLabel('Confirmar contraseña').fill('Catastro2026!')
}

test('#606 · el correo y la CURP que ya tienen cuenta se dicen en su campo', async ({ page }) => {
  await page.route('**/api/v1/cuentas', (r) =>
    r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: {
        type: 'validacion-fallida',
        title: 'Hay datos por corregir',
        status: 422,
        campos: {
          correo: 'Este correo ya está registrado en otra cuenta. Si es tuyo, inicia sesión o recupera tu contraseña.',
          curp: 'Esta CURP ya está registrada en otra cuenta. Si es tuya, inicia sesión o recupera tu contraseña.',
        },
      },
    }),
  )
  await llenar(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByText('Este correo ya está registrado en otra cuenta.', { exact: false })).toBeVisible()
  await expect(page.getByText('Esta CURP ya está registrada en otra cuenta.', { exact: false })).toBeVisible()
  await expect(page.getByLabel('Correo Electrónico')).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByLabel('CURP (18 car.)')).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toHaveCount(0)
})

test('#606 · el celular y el RFC que ya tienen cuenta no dejan seguir; al cambiarlos sí', async ({ page }) => {
  let intentos = 0
  await page.route('**/api/v1/cuentas', (r) => {
    intentos += 1
    if (intentos === 1)
      return r.fulfill({
        status: 422,
        contentType: 'application/problem+json',
        json: {
          type: 'validacion-fallida',
          title: 'Hay datos por corregir',
          status: 422,
          campos: {
            celular: 'Este celular ya está registrado en otra cuenta. Escribe otro número.',
            rfc: 'Este RFC ya está registrado en otra cuenta. Revisa que esté bien escrito.',
          },
        },
      })
    return r.fulfill({ status: 201, json: { estado: 'pendiente', mensaje: 'Te enviamos un enlace', curp_en_otra_cuenta: false } })
  })
  await llenar(page)
  await page.getByLabel('RFC (13 caracteres) (opcional)').fill('PEPA900101AB1')
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByText('Este celular ya está registrado en otra cuenta.', { exact: false })).toBeVisible()
  await expect(page.getByText('Este RFC ya está registrado en otra cuenta.', { exact: false })).toBeVisible()
  await expect(page.getByLabel('Celular (10 dígitos)')).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toHaveCount(0)

  await page.getByLabel('Celular (10 dígitos)').fill('2297654321')
  await page.getByLabel('RFC (13 caracteres) (opcional)').fill('')
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  expect(intentos).toBe(2)
})

test('#606 · la CURP solo declarada en otra cuenta se señala al terminar el registro', async ({ page }) => {
  await page.route('**/api/v1/cuentas', (r) =>
    r.fulfill({ status: 201, json: { estado: 'pendiente', mensaje: 'Te enviamos un enlace', curp_en_otra_cuenta: true } }),
  )
  await llenar(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  const avisos = page.getByRole('list', { name: 'Avisos del registro' })
  await expect(avisos.getByText(/Esa CURP también aparece en otra cuenta/)).toBeVisible()
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
})

test('#606 · sin nada repetido no aparece ningún aviso', async ({ page }) => {
  await page.route('**/api/v1/cuentas', (r) =>
    r.fulfill({ status: 201, json: { estado: 'pendiente', mensaje: 'Te enviamos un enlace', curp_en_otra_cuenta: false } }),
  )
  await llenar(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  await expect(page.getByRole('list', { name: 'Avisos del registro' })).toHaveCount(0)
})
