import { expect, test, type Page } from '@playwright/test'

// #960: la lupa del encabezado busca trámites, acciones y la Ayuda sin sesión y sin llamar al servidor.

async function abrirBuscador(page: Page, ancho: number) {
  await page.setViewportSize({ width: ancho, height: 900 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  const lupa = page.getByRole('banner').getByRole('button', { name: 'Buscar' })
  await expect(lupa).toBeVisible()
  await lupa.click()
  const dialogo = page.getByRole('dialog', { name: 'Buscar en el portal' })
  await expect(dialogo).toBeVisible()
  return dialogo
}

for (const ancho of [360, 1280]) {
  test(`#960 · a ${ancho} px sin sesión, «predial» encuentra el pago y la constancia, y el resultado abre su página`, async ({ page }) => {
    const dialogo = await abrirBuscador(page, ancho)
    await dialogo.getByRole('searchbox').fill('PREDIAL')
    const resultados = dialogo.getByRole('list', { name: 'Resultados' })
    await expect(resultados.getByRole('link', { name: /Pagar el impuesto predial/ })).toBeVisible()
    await expect(resultados.getByRole('link', { name: /Constancia de no adeudo/ })).toBeVisible()
    await resultados.getByRole('link', { name: /Constancia de no adeudo/ }).click()
    await expect(page).toHaveURL('/servicios/no_adeudo')
    await expect(dialogo).toBeHidden()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  })
}

test('#960 · sin acentos y con sinónimos: «vendi mi casa» y «qr» llevan a su página', async ({ page }) => {
  let dialogo = await abrirBuscador(page, 1280)
  await dialogo.getByRole('searchbox').fill('vendi mi casa')
  await expect(dialogo.getByRole('link').first()).toContainText('Cambio de propietario')
  await dialogo.getByRole('searchbox').fill('qr')
  await dialogo.getByRole('link', { name: /Verificar un documento/ }).click()
  await expect(page).toHaveURL('/verificar')

  dialogo = await abrirBuscador(page, 1280)
  await expect(dialogo.getByRole('searchbox')).toHaveValue('')
  await dialogo.getByRole('searchbox').fill('olvidé contraseña')
  await dialogo.getByRole('link', { name: /¿Qué hago si olvidé mi contraseña/ }).click()
  await expect(page).toHaveURL(/\/ayuda\?pregunta=/)
  // La pregunta llega abierta.
  await expect(page.locator('details[open]').getByText('¿Qué hago si olvidé mi contraseña de acceso?')).toBeVisible()
})

test('#960 · sin resultados dice «No encontramos eso» con el teléfono y la Ayuda', async ({ page }) => {
  const dialogo = await abrirBuscador(page, 360)
  await dialogo.getByRole('searchbox').fill('xilófono')
  await expect(dialogo.getByText('No encontramos eso.')).toBeVisible()
  await expect(dialogo.locator('a[href^="tel:"]')).toBeVisible()
  await dialogo.getByRole('link', { name: 'Consultar la Ayuda' }).click()
  await expect(page).toHaveURL('/ayuda')
})
