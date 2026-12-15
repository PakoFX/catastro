import { expect, test, type Page } from '@playwright/test'
import { datosMoral } from './datos-cuenta'

// #679, #1091 · RF-CTA-13: con la corrección pedida, «Mi identidad» deja subir de nuevo, la INE se sube por los dos lados
// y un archivo rechazado dice por qué. En revisión ya no se cambia nada. API simulada (page.route), sin base.

const moral = {
  rol: 'MOR',
  nombre: 'Demo Moral',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const observada = {
  probada: false,
  tipo_persona: 'moral',
  estado: 'observada',
  motivo: 'La identificación no se lee',
  documentos: [
    { clave: 'ACTA_CONSTITUTIVA', nombre: 'Acta constitutiva', subido_en: '2026-12-10T10:00:00Z' },
    { clave: 'INE', nombre: 'Identificación oficial', subido_en: '2026-12-10T10:00:00Z' },
  ],
  datos: datosMoral,
}

async function simular(page: Page, identidad: object = observada) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: moral }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: identidad }))
  await page.route('**/api/v1/cuentas/identidad/documentos', (r) =>
    r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { type: 'validacion', title: 'Hay datos por corregir', status: 422, campos: { archivo: 'Solo se aceptan PDF, JPG o PNG' } },
    }),
  )
}

test('#1091 · en revisión no se ve «Subir de nuevo»: los documentos esperan al Gestor', async ({ page }) => {
  await simular(page, { ...observada, estado: 'por_revisar', motivo: null })
  await page.goto('/identidad')
  await expect(page.getByText('Tus documentos están en revisión. Si el Gestor te pide corregir alguno, aquí podrás subirlo de nuevo.')).toBeVisible()
  await expect(page.getByText('Recibido el', { exact: false }).first()).toBeVisible()
  await expect(page.getByRole('button', { name: /Subir/ })).toHaveCount(0)
})

test('#679, #1091 · con la corrección pedida se sube de nuevo y la INE pide los dos lados', async ({ page }) => {
  await simular(page)
  await page.goto('/identidad')
  await expect(page.getByText('Sube de nuevo el documento que te pidieron corregir.', { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Subir de nuevo Identificación oficial' }).click()
  await expect(page.getByRole('dialog').getByText('Sube los dos lados de tu INE')).toBeVisible()
  await expect(page.getByRole('dialog').getByRole('button', { name: 'Tengo un PDF con los dos lados' })).toBeVisible()
})

test('#679 · un archivo rechazado dice el motivo, no «Hay datos por corregir»', async ({ page }) => {
  await simular(page)
  await page.goto('/identidad')
  await expect(page.getByRole('button', { name: 'Subir de nuevo Acta constitutiva' })).toBeVisible()
  await page.locator('input[type=file]').first().setInputFiles({ name: 'acta.exe', mimeType: 'application/octet-stream', buffer: Buffer.from('MZ ejecutable') })
  await expect(page.getByText('Solo se aceptan PDF, JPG o PNG')).toBeVisible()
  await expect(page.getByText('Hay datos por corregir')).toHaveCount(0)
})
