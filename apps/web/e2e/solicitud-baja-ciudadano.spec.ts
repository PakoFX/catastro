import { expect, test, type Page } from '@playwright/test'
import { datosCuenta } from './datos-cuenta'

// #914: en «Mi identidad» el ciudadano ya no elimina su cuenta: solicita la baja con motivo y contraseña, y ve en
// qué va su solicitud. API simulada.
const ciudadano = {
  rol: 'CIU',
  nombre: 'Demo Ciudadano',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const identidad = { probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [], datos: datosCuenta }
const problema = (status: number, detail: string, campos?: Record<string, string>) => ({
  status,
  contentType: 'application/problem+json',
  json: { type: 'about:blank', status, title: 'No se pudo', detail, ...(campos ? { campos } : {}) },
})
const solicitud = (estado: 'pendiente' | 'rechazada', motivo_decision: string | null = null) => ({
  id: 1, motivo: 'Ya no vivo en Coatzacoalcos', estado, pedida_en: '2026-12-10T16:00:00Z', decidida_en: null, motivo_decision,
})

async function simular(page: Page, inicial: unknown, respuestas: Parameters<typeof problema>[]) {
  const enviados: unknown[] = []
  let actual = inicial
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: identidad }))
  await page.route('**/api/v1/cuentas/actual/solicitud-baja', (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: { solicitud: actual } })
    enviados.push(r.request().postDataJSON())
    const siguiente = respuestas[enviados.length - 1]
    if (siguiente) return r.fulfill(problema(...siguiente))
    actual = solicitud('pendiente')
    return r.fulfill({ status: 201, json: actual })
  })
  await page.goto('/identidad')
  return enviados
}

test('#914 · el ciudadano solicita la baja con motivo y contraseña; ya no hay «Eliminar mi cuenta»', async ({ page }) => {
  const enviados = await simular(page, null, [[422, 'Revisa tu contraseña', { contrasena: 'La contraseña no es correcta' }]])
  await expect(page.getByRole('button', { name: 'Solicitar la baja' })).toBeVisible()
  await expect(page.getByRole('button', { name: /Eliminar mi cuenta/ })).toHaveCount(0)
  await page.getByRole('button', { name: 'Solicitar la baja' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Solicitar la baja de mi cuenta' })

  // Sin motivo ni contraseña no se manda nada.
  await dialogo.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(dialogo.getByText('Escribe por qué, con al menos 10 letras')).toBeVisible()
  await expect(dialogo.getByText('Escribe tu contraseña', { exact: true })).toBeVisible()
  expect(enviados).toHaveLength(0)

  await dialogo.getByLabel('¿Por qué quieres la baja?').fill('Ya no vivo en Coatzacoalcos')
  await dialogo.getByLabel('Contraseña', { exact: true }).fill('otra-contrasena')
  await dialogo.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(dialogo.getByText('La contraseña no es correcta')).toBeVisible()

  await dialogo.getByLabel('Contraseña', { exact: true }).fill('una-contrasena-larga')
  await dialogo.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(page.getByText('Recibimos tu solicitud de baja. Te avisaremos por correo.')).toBeVisible()
  await expect(page.getByText(/La está revisando la administración/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Solicitar la baja' })).toHaveCount(0)
  expect(enviados).toEqual([
    { motivo: 'Ya no vivo en Coatzacoalcos', contrasena: 'otra-contrasena' },
    { motivo: 'Ya no vivo en Coatzacoalcos', contrasena: 'una-contrasena-larga' },
  ])
})

test('#914 · con la solicitud rechazada ve el motivo y puede volver a pedirla', async ({ page }) => {
  await simular(page, solicitud('rechazada', 'Tienes un pago de predial en curso'), [])
  await expect(page.getByText(/no se aceptó: Tienes un pago de predial en curso/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Solicitar la baja' })).toBeVisible()
})
