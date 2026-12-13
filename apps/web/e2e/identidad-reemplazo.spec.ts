import { expect, test, type Page } from '@playwright/test'
import { datosMoral } from './datos-cuenta'

// #679 · RF-CTA-13: en revisión, «Mi identidad» deja cambiar un archivo sin perder el lugar en la fila, la INE se sube
// por los dos lados y un archivo rechazado dice por qué. API simulada (page.route), sin base.

const moral = {
  rol: 'MOR',
  nombre: 'Demo Moral',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const enRevision = {
  probada: false,
  tipo_persona: 'moral',
  estado: 'por_revisar',
  motivo: null,
  documentos: [
    { clave: 'ACTA_CONSTITUTIVA', nombre: 'Acta constitutiva', subido_en: '2026-12-10T10:00:00Z' },
    { clave: 'INE', nombre: 'Identificación oficial', subido_en: '2026-12-10T10:00:00Z' },
  ],
  datos: datosMoral,
}

async function simular(page: Page) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: moral }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: enRevision }))
  await page.route('**/api/v1/cuentas/identidad/documentos', (r) =>
    r.fulfill({
      status: 422,
      contentType: 'application/problem+json',
      json: { type: 'validacion', title: 'Hay datos por corregir', status: 422, campos: { archivo: 'Solo se aceptan PDF, JPG o PNG' } },
    }),
  )
}

test('#679 · en revisión, cambiar un archivo conserva el lugar y la INE pide los dos lados', async ({ page }) => {
  await simular(page)
  await page.goto('/identidad')
  await expect(page.getByText('Si cambias un archivo, reemplaza al anterior y conservas tu lugar en la fila.')).toBeVisible()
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
