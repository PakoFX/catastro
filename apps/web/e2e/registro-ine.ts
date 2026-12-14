import type { Page } from '@playwright/test'

// #966: el registro pide la INE. Respuesta simulada del registro y ayudantes para elegir y subir la INE.

export const cuentaCreada = (curpEnOtraCuenta = false) => ({
  estado: 'pendiente',
  mensaje: 'Te enviamos un enlace',
  curp_en_otra_cuenta: curpEnOtraCuenta,
  token_identidad: 'token-ine',
})

/** La subida de la INE con el token del registro; por omisión responde que se guardó. */
export async function simularIne(page: Page, status = 204) {
  await page.route('**/api/v1/cuentas/registro/ine', (r) =>
    status === 204
      ? r.fulfill({ status })
      : r.fulfill({ status, contentType: 'application/problem+json', json: { type: 'interno', title: 'Ocurrió un error, intenta de nuevo', status } }),
  )
}

/** Elige un PDF con los dos lados de la INE en el formulario de registro. */
export async function elegirIne(page: Page) {
  await page.getByRole('button', { name: /Agregar INE/ }).click()
  await page.locator('input[accept=".pdf,application/pdf"]').setInputFiles({ name: 'ine.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4 ine') })
  await page.getByText('ine.pdf').waitFor()
}
