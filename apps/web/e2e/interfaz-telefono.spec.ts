import { expect, test, type Page } from '@playwright/test'

// #773: el menú «Agregar predios» cortaba sus botones, el encabezado del ciudadano ocupaba tres renglones en 360 px
// y «Verificar» vacío en la portada mostraba el globo del navegador en inglés. API simulada (page.route).

const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const moral = {
  rol: 'MOR',
  nombre: 'Inmobiliaria del Golfo de Coatzacoalcos S.A. de C.V.',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'],
}
const mio = {
  uuid: UUID,
  clave: '0104000010100100700001',
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '100.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
}

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: moral }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/vinculaciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${UUID}`, (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))
}

const sinDesbordeHorizontal = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)

for (const ancho of [360, 1280]) {
  test(`#773 · a ${ancho} px el menú «Agregar predios» cabe en la pantalla y no corta sus botones`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 800 })
    await simularApi(page)
    await page.goto('/mis-predios')
    await page.getByText('Agregar predios', { exact: true }).click()
    const botones = ['Agregar solicitud de predio', 'Alta a nombre de otro', 'Vincular predio']
    for (const nombre of botones) {
      // Alta y vincular abren su pantalla (enlaces); el alta a nombre de otro sigue siendo un diálogo.
      const boton = page.getByRole(nombre === 'Alta a nombre de otro' ? 'button' : 'link', { name: nombre, exact: true })
      await expect(boton).toBeVisible()
      const caja = (await boton.boundingBox())!
      expect(caja.x).toBeGreaterThanOrEqual(0)
      expect(caja.x + caja.width).toBeLessThanOrEqual(ancho)
      // El texto baja de renglón en vez de salirse del botón.
      expect(await boton.evaluate((b) => b.scrollWidth <= b.clientWidth)).toBe(true)
      // Y el botón no se sale del menú.
      const menu = (await boton.locator('xpath=..').boundingBox())!
      expect(caja.x + caja.width).toBeLessThanOrEqual(menu.x + menu.width + 0.5)
    }
    expect(await sinDesbordeHorizontal(page)).toBe(true)
  })
}

test('#773 · a 360 px el encabezado del ciudadano ocupa dos renglones y conserva todos sus accesos', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await simularApi(page)
  await page.goto('/')
  const encabezado = page.getByRole('banner')
  const menu = encabezado.getByRole('navigation', { name: 'Principal' })
  await expect(menu.getByRole('link')).toHaveText(['Inicio', 'Verificar documento', 'Mis predios', 'Mis trámites', 'Pagos del predial', 'Mi identidad'])
  const cerrar = encabezado.getByRole('button', { name: 'Cerrar sesión' })
  await expect(cerrar).toBeVisible()
  await expect(encabezado.getByText(moral.nombre, { exact: true })).toBeVisible()

  // Logotipo y cuenta en el mismo renglón; los enlaces, todos en el renglón de abajo.
  const logo = (await encabezado.getByRole('link', { name: /Ir al inicio/ }).boundingBox())!
  const cuenta = (await cerrar.boundingBox())!
  expect(Math.abs(logo.y + logo.height / 2 - (cuenta.y + cuenta.height / 2))).toBeLessThan(8)
  const alturas = await menu.getByRole('link').evaluateAll((enlaces) => enlaces.map((e) => e.getBoundingClientRect().top))
  expect(new Set(alturas.map(Math.round)).size).toBe(1)
  expect(alturas[0]).toBeGreaterThan(logo.y + logo.height - 1)
  // Barra de accesibilidad + dos renglones; antes eran más de 200 px.
  expect((await encabezado.boundingBox())!.height).toBeLessThanOrEqual(160)
  expect(await sinDesbordeHorizontal(page)).toBe(true)

  // Los enlaces que no caben se alcanzan deslizando la tira.
  const ultimo = menu.getByRole('link', { name: 'Mi identidad' })
  await ultimo.scrollIntoViewIfNeeded()
  await expect(ultimo).toBeInViewport()
  expect(await sinDesbordeHorizontal(page)).toBe(true)
})

test('#773 · «Verificar» vacío en la portada muestra el mensaje propio y no el globo del navegador', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401, contentType: 'application/problem+json', json: { status: 401, title: 'No autenticado' } }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))
  await page.goto('/')
  const campo = page.getByLabel('Enlace o código del QR')
  await expect(campo).toBeVisible()
  await campo.locator('xpath=ancestor::form').getByRole('button', { name: 'Verificar', exact: true }).click()
  await expect(page.getByText('Pega el enlace o el código del QR.', { exact: true })).toBeVisible()
  await expect(campo).toHaveAttribute('aria-invalid', 'true')
  // Sin `required` nativo, el navegador no tiene mensaje propio que mostrar.
  expect(await campo.evaluate((c: HTMLInputElement) => c.validationMessage)).toBe('')
  await expect(page).toHaveURL((url) => url.pathname === '/')
})

for (const ancho of [360, 768, 1280, 1920]) {
  for (const conSesion of [true, false]) {
    test(`#957 · a ${ancho} px ${conSesion ? 'con' : 'sin'} sesión la cuenta queda a la derecha, en el renglón del logotipo`, async ({ page }) => {
      await page.setViewportSize({ width: ancho, height: 900 })
      if (conSesion) await simularApi(page)
      else await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
      await page.goto('/')
      const encabezado = page.getByRole('banner')
      const inicio = encabezado.getByRole('link', { name: /Ir al inicio/ })
      const cuenta = conSesion ? encabezado.getByRole('button', { name: 'Cerrar sesión' }) : encabezado.getByRole('link', { name: 'Iniciar sesión' })
      await expect(cuenta).toBeVisible()
      const logo = (await inicio.boundingBox())!
      const caja = (await cuenta.boundingBox())!
      const derecha = await inicio.evaluate((e) => {
        const c = e.parentElement!
        return c.getBoundingClientRect().right - parseFloat(getComputedStyle(c).paddingRight)
      })
      expect(Math.abs(caja.x + caja.width - derecha)).toBeLessThan(2)
      expect(Math.abs(logo.y + logo.height / 2 - (caja.y + caja.height / 2))).toBeLessThan(8)
      expect(await sinDesbordeHorizontal(page)).toBe(true)
    })
  }
}
