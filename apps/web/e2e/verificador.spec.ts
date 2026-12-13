import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070d'
const UUID_CEDULA = '01a1d405-582f-7a5c-aa4b-0cc1dec0070e'
const vigente = {
  resultado: 'vigente',
  tipo: 'recibo_oficial',
  folio: 'REC-2026-0000001',
  clave: null,
  emitido_en: '2026-11-13T21:39:03Z',
  vigente_hasta: null,
}
const cedula = {
  ...vigente,
  tipo: 'cedula',
  folio: 'CED-2026-0000001',
  clave: '0104000010100100200006',
  vigente_hasta: '2027-02-11',
}

async function simularApi(page: Page, { esperar }: { esperar?: Promise<void> } = {}) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401, contentType: 'application/problem+json', json: { status: 401, title: 'No autenticado' } }))
  await page.route('**/api/v1/verificar/*', async (r) => {
    await esperar
    if (r.request().url().endsWith(UUID)) await r.fulfill({ json: vigente })
    else if (r.request().url().endsWith(UUID_CEDULA)) await r.fulfill({ json: cedula })
    else await r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No encontrado' } })
  })
}

test('RF-45 · muestra el estado del documento sin datos personales', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/v/${UUID}`)
  await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
  await expect(page.getByText('Vigente', { exact: true })).toBeVisible()
  await expect(page.getByText('REC-2026-0000001')).toBeVisible()
  await expect(page.getByText('Sin vencimiento')).toBeVisible()
  await expect(page.getByText('Clave catastral', { exact: true })).toHaveCount(0)
})

test('#874 · el verificador conserva la clave catastral de la cédula', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/v/${UUID_CEDULA}`)
  const resultado = page.getByRole('status').filter({ has: page.getByRole('heading', { name: 'Documento auténtico' }) })
  await expect(resultado.getByText('Cédula catastral', { exact: true })).toBeVisible()
  await expect(resultado.getByText('Clave catastral', { exact: true })).toBeVisible()
  await expect(resultado.getByText(cedula.clave, { exact: true })).toBeVisible()
})

test('#645 · /verificar no promete verificar órdenes de pago', async ({ page }) => {
  await simularApi(page)
  await page.goto('/verificar')
  await expect(page.getByText(/cédula, constancia o recibo de pago del Catastro/)).toBeVisible()
  await expect(page.getByText(/\borden\b/i)).toHaveCount(0)
})

test('#644 · el límite muestra un aviso de espera y permite volver a verificar', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 900 })
  await simularApi(page)
  let limitado = true
  let soltar = () => {}
  const espera = new Promise<void>((resolver) => { soltar = resolver })
  const aviso = 'Hay demasiados intentos desde tu conexión; espera unos minutos e inténtalo de nuevo'
  await page.route('**/api/v1/verificar/*', async (r) => {
    if (!limitado) {
      await r.fulfill({ json: vigente })
      return
    }
    await espera
    await r.fulfill({
      status: 429,
      contentType: 'application/problem+json',
      headers: { 'Retry-After': '60' },
      json: { type: 'demasiadas-solicitudes', status: 429, title: 'Demasiados intentos', detail: aviso },
    })
  })

  await page.goto(`/v/${UUID}`)
  await expect(page.getByRole('status', { name: 'Verificando el documento' })).toBeVisible()
  const formulario = {
    campo: page.getByLabel('Verificar otro documento'),
    escanear: page.getByRole('button', { name: /Escanear código QR/ }),
  }
  await sinBrincos(page, formulario, async () => {
    soltar()
    await expect(page.getByRole('alert').filter({ hasText: aviso })).toBeVisible()
  })
  await expect(page.getByRole('heading', { name: 'No encontramos este documento' })).toHaveCount(0)
  limitado = false
  await sinBrincos(page, formulario, async () => {
    await page.getByRole('button', { name: 'Reintentar' }).click()
    await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
  })
})

test('RF-45 · la página no brinca al cargar el resultado', async ({ page }) => {
  let soltar = () => {}
  await simularApi(page, { esperar: new Promise<void>((r) => (soltar = r)) })
  await page.goto(`/v/${UUID}`)
  const campo = page.getByLabel('Verificar otro documento')
  await expect(campo).toBeVisible()
  await sinBrincos(page, { campo, escanear: page.getByRole('button', { name: /Escanear código QR/ }) }, async () => {
    soltar()
    await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
  })
})

test('RF-45 · otro código, uno inexistente y un error del campo no mueven el formulario', async ({ page }) => {
  await simularApi(page)
  await page.goto(`/v/${UUID}`)
  await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
  const campo = page.getByLabel('Verificar otro documento')
  const elementos = { campo, escanear: page.getByRole('button', { name: /Escanear código QR/ }) }

  await sinBrincos(page, elementos, async () => {
    await campo.fill('no es un código')
    await page.getByRole('button', { name: 'Verificar', exact: true }).click()
    await expect(page.getByText(/Pega el enlace o el código del QR/)).toBeVisible()
  })
  await sinBrincos(page, elementos, async () => {
    await campo.fill(`https://catastro.example/v/01a1d405-0000-7000-8000-000000000000`)
    await page.getByRole('button', { name: 'Verificar', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'No encontramos este documento' })).toBeVisible()
  })
})

test('KAT-7 · sin un documento a la vista, el campo pide el código y su error no mueve el formulario', async ({ page }) => {
  await simularApi(page)
  await page.goto('/verificar')
  const campo = page.getByLabel('Código o enlace del QR')
  await expect(campo).toBeVisible()
  await expect(page.getByText('Verificar otro documento')).toHaveCount(0)
  await sinBrincos(page, { campo, escanear: page.getByRole('button', { name: /Escanear código QR/ }) }, async () => {
    await page.getByRole('button', { name: 'Verificar', exact: true }).click()
    await expect(page.getByText('Pega el enlace o el código del QR', { exact: true })).toBeVisible()
  })
  await campo.fill(UUID)
  await page.getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
  await expect(page.getByLabel('Verificar otro documento')).toBeVisible()
})

for (const ancho of [360, 1280]) {
  test(`KAT-7 · si el servidor falla se puede reintentar sin que nada brinque, a ${ancho} px`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simularApi(page)
    let falla = true
    let soltar = () => {}
    let espera = new Promise<void>((r) => (soltar = r))
    await page.route('**/api/v1/verificar/*', async (r) => {
      await espera
      if (falla) await r.fulfill({ status: 500, contentType: 'application/problem+json', json: { status: 500, title: 'Ocurrió un error, intenta de nuevo' } })
      else await r.fulfill({ json: vigente })
    })
    await page.goto(`/v/${UUID}`)
    const campo = page.getByLabel('Verificar otro documento')
    const elementos = { campo, escanear: page.getByRole('button', { name: /Escanear código QR/ }) }
    const cargando = page.getByRole('status', { name: 'Verificando el documento' })
    const reintentar = page.getByRole('button', { name: 'Reintentar' })
    await expect(cargando).toHaveAttribute('aria-busy', 'true')
    await sinBrincos(page, elementos, async () => {
      soltar()
      await expect(reintentar).toBeVisible()
    })
    await expect(page.getByRole('alert').filter({ hasText: 'Ocurrió un error, intenta de nuevo' })).toBeVisible()

    falla = false
    espera = new Promise<void>((r) => (soltar = r))
    await sinBrincos(page, elementos, async () => {
      await reintentar.click()
      await expect(cargando).toBeVisible()
    })
    await sinBrincos(page, elementos, async () => {
      soltar()
      await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible()
    })
    await expect(reintentar).toHaveCount(0)
  })
}
