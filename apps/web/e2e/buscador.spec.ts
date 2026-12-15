import { expect, test, type Page } from '@playwright/test'

// #960: el buscador de Inicio busca trámites, acciones y la Ayuda sin sesión y sin llamar al servidor.

async function abrirBuscador(page: Page, ancho: number) {
  await page.setViewportSize({ width: ancho, height: 900 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  await expect(page.getByRole('banner').getByRole('button', { name: 'Buscar' })).toHaveCount(0)
  const buscador = page.getByRole('search', { name: 'Buscar en el portal' })
  await expect(buscador).toBeVisible()
  return buscador
}

for (const ancho of [360, 1280]) {
  test(`#960 · a ${ancho} px sin sesión, «predial» encuentra el pago y la constancia, y el resultado abre su página`, async ({ page }) => {
    const buscador = await abrirBuscador(page, ancho)
    await buscador.getByRole('searchbox').fill('PREDIAL')
    const resultados = buscador.getByRole('list', { name: 'Resultados' })
    await expect(resultados.getByRole('link', { name: /Pagar el impuesto predial/ })).toBeVisible()
    await expect(resultados.getByRole('link', { name: /Constancia de no adeudo/ })).toBeVisible()
    await resultados.getByRole('link', { name: /Constancia de no adeudo/ }).click()
    await expect(page).toHaveURL('/servicios/no_adeudo')
    await expect(buscador).toBeHidden()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  })
}

test('#960 · sin acentos y con sinónimos: «vendi mi casa» y «qr» llevan a su página', async ({ page }) => {
  let buscador = await abrirBuscador(page, 1280)
  await buscador.getByRole('searchbox').fill('vendi mi casa')
  await expect(buscador.getByRole('link').first()).toContainText('Cambio de propietario')
  await buscador.getByRole('searchbox').fill('qr')
  await buscador.getByRole('link', { name: /Verificar un documento/ }).click()
  await expect(page).toHaveURL('/verificar')

  buscador = await abrirBuscador(page, 1280)
  await expect(buscador.getByRole('searchbox')).toHaveValue('')
  await buscador.getByRole('searchbox').fill('olvidé contraseña')
  await buscador.getByRole('link', { name: /¿Qué hago si olvidé mi contraseña/ }).click()
  await expect(page).toHaveURL(/\/ayuda\?pregunta=/)
  // La pregunta llega abierta.
  await expect(page.locator('details[open]').getByText('¿Qué hago si olvidé mi contraseña de acceso?')).toBeVisible()
})

test('#960 · sin resultados dice «No encontramos eso» con el teléfono y la Ayuda', async ({ page }) => {
  const buscador = await abrirBuscador(page, 360)
  await buscador.getByRole('searchbox').fill('xilófono')
  await expect(buscador.getByText('No encontramos eso.')).toBeVisible()
  await expect(buscador.locator('a[href^="tel:"]')).toBeVisible()
  await buscador.getByRole('link', { name: 'Consultar la Ayuda' }).click()
  await expect(page).toHaveURL('/ayuda')
})
