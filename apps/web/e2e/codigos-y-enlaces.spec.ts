import { expect, test } from '@playwright/test'
import { cuentaCreada, elegirIne, simularIne } from './registro-ine'

// #772: los códigos y enlaces dicen la verdad sobre la espera, y la espera sobrevive a recargar. API simulada.
test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
})

test('#772 · «Enviar código» se apaga 60 s, sigue apagado al recargar y avisa cuando el enlace gastó sus envíos', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-12-11T12:00:00Z') })
  let envios = 0
  await page.route('**/api/v1/cuentas/restablecer/codigo', (r) => {
    envios += 1
    return envios === 1
      ? r.fulfill({ status: 202, json: { enviado: true, espera_segundos: 60 } })
      : r.fulfill({
          status: 409,
          contentType: 'application/problem+json',
          json: { type: 'conflicto', title: 'Conflicto', status: 409, detail: 'Ya se mandaron los 3 códigos de este enlace. Pide un enlace nuevo.' },
        })
  })
  await page.goto('/restablecer?token=abcdefghijklmnopqrstuvwxyz')
  await page.getByRole('button', { name: 'Enviar código' }).click()
  const boton = page.getByRole('button', { name: /^Otro en / })
  await expect(boton).toHaveText('Otro en 01:00')
  await expect(boton).toBeDisabled()
  await expect(page.getByText('Te mandamos un código al correo de tu cuenta. Si pides otro, solo sirve el último.')).toBeVisible()

  // Recargar no regala otro código.
  await page.reload()
  await expect(page.getByRole('button', { name: /^Otro en / })).toBeDisabled()
  await page.clock.fastForward(61_000)
  await page.getByRole('button', { name: 'Enviar código' }).click()
  await expect(page.getByRole('alert')).toContainText('Ya se mandaron los 3 códigos de este enlace. Pide un enlace nuevo.')
  await expect(page.getByRole('alert').getByRole('link', { name: 'Pedir un enlace nuevo' })).toHaveAttribute('href', '/recuperar')
  expect(envios).toBe(2)
})

test('#772 · «Recuperar» deja pedir otro enlace pasado el minuto', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-12-11T12:00:00Z') })
  const pedidos: unknown[] = []
  await page.route('**/api/v1/cuentas/recuperar', (r) => {
    pedidos.push(r.request().postDataJSON())
    return r.fulfill({ status: 202 })
  })
  await page.goto('/recuperar')
  await page.getByLabel('Correo, CURP o RFC').fill('ana@correo.mx')
  await page.getByRole('button', { name: 'Enviar enlace' }).click()
  await expect(page.getByText('solo sirve el último que pidas: uno nuevo anula al anterior')).toBeVisible()
  const otro = page.getByRole('button', { name: 'Pedir otro enlace' })
  await expect(otro).toBeDisabled()
  await expect(page.getByRole('timer')).toHaveText('Si no llega, puedes pedir otro en 01:00.')
  await page.clock.fastForward(60_000)
  await expect(otro).toBeEnabled()
  await otro.click()
  await expect(otro).toBeDisabled()
  expect(pedidos).toEqual([{ correo: 'ana@correo.mx' }, { correo: 'ana@correo.mx' }])
})

test('#772 · después del registro, recargar conserva «Revisa tu correo» y la espera del reenvío', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-12-11T12:00:00Z') })
  await page.route('**/api/v1/cuentas', (r) => r.fulfill({ status: 201, json: cuentaCreada() }))
  await page.goto('/registro')
  await page.getByLabel('Nombre(s)', { exact: true }).fill('Ana')
  await page.getByLabel('Primer Apellido').fill('Pérez')
  await page.getByLabel('CURP (18 car.)', { exact: true }).fill('PEGA900101MVZRRN09')
  await page.getByLabel('Correo Electrónico').fill('ana@correo.mx')
  await page.getByLabel('Celular (10 dígitos)').fill('9211234567')
  await page.getByLabel('Contraseña (Mínimo 12 caracteres)', { exact: true }).fill('Catastro2026!')
  await page.getByLabel('Confirmar contraseña', { exact: true }).fill('Catastro2026!')
  await elegirIne(page)
  await simularIne(page)
  await page.getByRole('button', { name: 'Completar Registro Catastral' }).click()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()

  await page.clock.fastForward(30_000)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Revisa tu correo' })).toBeVisible()
  await expect(page.getByText('ana@correo.mx', { exact: true })).toBeVisible()
  // Siguió corriendo: ya no está en 02:00.
  await expect(page.getByRole('timer')).toHaveText(/^Puedes reenviar en 01:\d{2}\.$/)
  await expect(page.getByRole('button', { name: 'Enviar otro enlace' })).toBeDisabled()

  await page.getByRole('button', { name: 'Crear otra cuenta' }).click()
  await expect(page.getByRole('button', { name: 'Completar Registro Catastral' })).toBeVisible()
})
