import { expect, test } from '@playwright/test'

// Visor municipal a pantalla completa: el mapa llena todo el <main> del personal (bajo la barra y junto al menú)
// y el panel de búsqueda y ficha flota encima. API simulada; las teselas responden vacío.

const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:ver:todos'] }

test('RF-MAP-04 — el visor busca por filtros sin texto', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const busqueda = /\/api\/v1\/predios(?:\?|$)/
  await page.route(busqueda, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto('/personal/visor-catastral')
  await expect(page.getByRole('searchbox')).toHaveValue('')

  const filtros = [
    { nombre: 'Zona', opcion: 'Suburbana', campo: 'zona', valor: 'suburbana' },
    { nombre: 'Uso', opcion: 'Comercial', campo: 'uso', valor: 'comercial' },
    { nombre: 'Tipo de registro', opcion: 'Ejido', campo: 'tipo_registro', valor: 'ejido' },
  ]
  const elegidos = new URLSearchParams()
  for (const { nombre, opcion, campo, valor } of filtros) {
    const selector = page.getByRole('combobox', { name: nombre, exact: true })
    await expect(selector).toHaveText('Todos')
    await selector.click()
    const peticion = page.waitForRequest(busqueda)
    await page.getByRole('option', { name: opcion, exact: true }).click()

    elegidos.set(campo, valor)
    const enviados = new URL((await peticion).url()).searchParams
    expect(enviados.has('q')).toBe(false)
    for (const [filtro, elegido] of elegidos) {
      expect(enviados.get(filtro)).toBe(elegido)
      expect(new URL(page.url()).searchParams.get(filtro)).toBe(elegido)
    }
  }

  const panel = page.locator('section[aria-labelledby="titulo-visor"]')
  expect(await panel.evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true)
})

test('#651 — el visor avisa si la búsqueda es corta, la guarda en la URL y muestra más resultados', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const busqueda = /\/api\/v1\/predios(?:\?|$)/
  const pedidos: URLSearchParams[] = []
  await page.route(busqueda, (r) => {
    const params = new URL(r.request().url()).searchParams
    pedidos.push(params)
    const cuantos = Number(params.get('por_pagina'))
    const elementos = Array.from({ length: Math.min(cuantos, 12) }, (_, i) => ({
      uuid: `01a26083-0000-7000-8000-${String(i).padStart(12, '0')}`,
      clave: `01040000101001007${String(i).padStart(5, '0')}`,
      colonia: 'Centro', calle_frente: 'Malecón', numero_postal: String(i + 1), titular: 'GARCÍA', uso: 'habitacional', estado: 'activo',
    }))
    return r.fulfill({ json: { elementos, total: 12 } })
  })
  await page.goto('/personal/visor-catastral')
  const caja = page.getByRole('searchbox')

  await caja.fill('ab')
  await page.getByRole('button', { name: 'Buscar', exact: true }).click()
  await expect(page.getByRole('alert')).toHaveText('Escribe al menos 3 letras o números para buscar.')
  expect(pedidos).toHaveLength(0)

  await caja.fill('Garcia')
  await expect(page.getByRole('alert')).toHaveCount(0)
  await page.getByRole('button', { name: 'Buscar', exact: true }).click()
  await expect(page.getByText('Resultados: 5 de 12')).toBeVisible()
  expect(new URL(page.url()).searchParams.get('q')).toBe('Garcia')
  expect(pedidos.at(-1)?.get('q')).toBe('Garcia')

  await page.getByRole('button', { name: 'Ver más resultados' }).click()
  await expect(page.getByText('Resultados (12):')).toBeVisible()
  expect(pedidos.at(-1)?.get('por_pagina')).toBe('15')
  await expect(page.getByRole('button', { name: 'Ver más resultados' })).toHaveCount(0)

  // Al recargar, la búsqueda sigue en la caja y en los resultados.
  await page.reload()
  await expect(caja).toHaveValue('Garcia')
  await expect(page.getByText('Resultados: 5 de 12')).toBeVisible()
})

test('RF-MAP · el mapa del visor llena el área de contenido y el panel flota encima', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral')
  await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible({ timeout: 15_000 })

  const main = await page.locator('main#contenido').boundingBox()
  const mapa = await page.getByRole('region', { name: 'Mapa Catastral Municipal' }).boundingBox()
  const panel = await page.locator('section[aria-labelledby="titulo-visor"]').boundingBox()
  expect(main && mapa && panel).toBeTruthy()
  // El mapa ocupa todo el <main> (sin el margen de las demás pantallas) y el <main> llega al fondo de la ventana.
  expect(Math.abs(mapa!.x - main!.x)).toBeLessThan(2)
  expect(Math.abs(mapa!.y - main!.y)).toBeLessThan(2)
  expect(Math.abs(mapa!.width - main!.width)).toBeLessThan(2)
  const leyenda = page.getByRole('list', { name: 'Simbología del mapa' })
  await expect(leyenda).toBeInViewport({ ratio: 1 })
  for (const texto of ['Colonia', 'Región', 'Manzana', 'Selección', 'Casa']) {
    await expect(leyenda.getByText(texto, { exact: true })).toBeVisible()
  }
  const caja = (await leyenda.boundingBox())!
  expect(caja.y).toBeCloseTo(mapa!.y + mapa!.height, 0)
  expect(caja.y + caja.height).toBeCloseTo(main!.y + main!.height, 0)
  const alto = page.viewportSize()!.height
  expect(main!.y + main!.height).toBeGreaterThan(alto - 80) // solo queda abajo la franja de «PROTOTIPO ACADÉMICO»
  // El panel queda dentro del mapa, encima.
  expect(panel!.x).toBeGreaterThanOrEqual(mapa!.x)
  expect(panel!.y + panel!.height).toBeLessThanOrEqual(mapa!.y + mapa!.height + 1)
  await page.screenshot({ path: `test-results/visor-${test.info().project.name}.png` })

  // Plegado: queda solo el título y el mapa se ve completo; desplegar regresa la búsqueda.
  const plegar = page.getByRole('button', { name: 'Ocultar panel del visor' })
  await expect(plegar).toHaveAttribute('aria-expanded', 'true')
  await plegar.click()
  await expect(page.getByRole('searchbox')).toBeHidden()
  const plegado = await page.locator('section[aria-labelledby="titulo-visor"]').boundingBox()
  expect(plegado!.height).toBeLessThan(panel!.height / 2)
  await page.screenshot({ path: `test-results/visor-plegado-${test.info().project.name}.png` })
  await page.getByRole('button', { name: 'Mostrar panel del visor' }).click()
  await expect(page.getByRole('searchbox')).toBeVisible()
})

test('RF-MAP · el visor va hasta el predio que llega en la URL', async ({ page }) => {
  const uuid = '01a25477-ea37-74a1-aab2-6ff5d23c89ec'
  const teselas: { z: number; x: number; y: number }[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => {
    const m = /tiles\/(?:[a-z]+\/)?(\d+)\/(\d+)\/(\d+)/.exec(r.request().url())
    if (m) teselas.push({ z: Number(m[1]), x: Number(m[2]), y: Number(m[3]) })
    return r.fulfill({ status: 204 })
  })
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route(`**/api/v1/predios/${uuid}`, (r) => r.fulfill({ status: 404, json: { status: 404, title: 'No existe' } }))
  await page.route(`**/api/v1/predios/${uuid}/geometria`, (r) =>
    r.fulfill({
      json: {
        type: 'Feature',
        id: uuid,
        bbox: [-94.4321, 18.1371, -94.4316, 18.1375],
        geometry: { type: 'MultiPolygon', coordinates: [] },
        properties: { clave: null, uso: 'habitacional', categoria: 'casa', niveles: 1, variante: 0 },
      },
    }),
  )
  await page.goto(`/personal/visor-catastral?predio=${uuid}`)
  // Las teselas de lotes solo se piden a nivel de calle (z ≥ 16.5).
  // Y la tesela que contiene el predio está entre las pedidas: el mapa llegó al lugar, no solo se acercó.
  const contiene = ({ z, x, y }: { z: number; x: number; y: number }) => {
    const n = 2 ** z
    const lat = (18.1373 * Math.PI) / 180
    const tx = Math.floor(((-94.43185 + 180) / 360) * n)
    const ty = Math.floor(((1 - Math.log(Math.tan(lat) + 1 / Math.cos(lat)) / Math.PI) / 2) * n)
    return z >= 17 && x === tx && y === ty
  }
  await expect.poll(() => teselas.some(contiene), { timeout: 15_000 }).toBe(true)
})

test('PAK-14 · ADM sin `predio:ver:todos` recibe 403 al entrar al visor catastral', async ({ page }) => {
  const admin = { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos'] }
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: admin }))
  await page.goto('/personal/visor-catastral')
  await expect(page).toHaveURL((u) => u.pathname === '/error/403')
  await expect(page.getByText('Error 403')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'No tienes permiso para ver esta sección', level: 1 })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toHaveCount(0)
})

for (const rol of ['GES', 'DIR'] as const) {
  test(`PAK-14 · ${rol} con \`predio:ver:todos\` accede al visor catastral`, async ({ page }) => {
    const personal = { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['predio:ver:todos'] }
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: personal }))
    await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
    await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
    await page.goto('/personal/visor-catastral')
    await expect(page).toHaveURL((u) => u.pathname === '/personal/visor-catastral')
    await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible({ timeout: 15_000 })
  })
}

// #716: elegir un resultado deja la ficha a la vista; «Buscar» sin nada dice qué escribir; un clic lejos acerca el mapa.
for (const { ancho, alto } of [{ ancho: 390, alto: 844 }, { ancho: 1280, alto: 800 }]) {
  test(`#716 · a ${ancho} px, elegir un resultado deja la ficha a la vista`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: alto })
    const uuid = '01a26083-0000-7000-8000-000000000003'
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
    await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
    await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
    await page.route(/\/api\/v1\/predios(?:\?|$)/, (r) =>
      r.fulfill({
        json: {
          total: 5,
          elementos: Array.from({ length: 5 }, (_, i) => ({
            uuid: `01a26083-0000-7000-8000-00000000000${i}`,
            clave: `0104000010100100700000${i}`,
            colonia: 'Centro', calle_frente: 'Magnolia', numero_postal: String(110 + i), titular: 'GARCÍA', uso: 'habitacional', estado: 'activo',
          })),
        },
      }),
    )
    await page.route(`**/api/v1/predios/${uuid}/geometria`, (r) =>
      r.fulfill({ json: { type: 'Feature', id: uuid, bbox: [-94.4321, 18.1371, -94.4316, 18.1375], geometry: { type: 'MultiPolygon', coordinates: [] }, properties: {} } }),
    )
    await page.route(`**/api/v1/predios/${uuid}`, (r) => r.fulfill({ status: 404, json: { status: 404, title: 'No existe' } }))
    await page.goto('/personal/visor-catastral?q=Magnolia')
    await page.getByRole('button', { name: /0104000010100100700000 *3/ }).click()
    await expect(page.getByText('Predio seleccionado')).toBeInViewport()
  })
}

test('#716 · «Buscar» sin texto ni filtros dice qué escribir', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral')
  await page.getByRole('button', { name: 'Buscar', exact: true }).click()
  await expect(page.getByRole('alert')).toHaveText('Escribe una clave, calle, colonia o titular.')
  await expect(page.getByRole('searchbox')).toHaveAttribute('aria-invalid', 'true')
})

test('#716 · un clic lejos acerca el mapa a ese punto y lo avisa', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  const teselas: number[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => {
    const m = /tiles\/(?:[a-z]+\/)?(\d+)\//.exec(r.request().url())
    if (m) teselas.push(Number(m[1]))
    return r.fulfill({ status: 204 })
  })
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral')
  const mapa = page.getByRole('region', { name: 'Mapa Catastral Municipal' })
  await expect(mapa.locator('canvas')).toBeVisible()
  await mapa.click({ position: { x: 900, y: 400 } })
  await expect(page.getByText(/Ya se ven los lotes/)).toBeVisible()
  // Las teselas de lotes solo se piden desde z16.5: el mapa sí se acercó.
  await expect.poll(() => teselas.some((z) => z >= 16), { timeout: 15_000 }).toBe(true)
})

// #718: cada casilla dice si su capa se ve a este zoom; «Lotes» apaga sus números y hay leyenda de colores.
test('#718 · las capas fuera de su zoom lo avisan y la leyenda trae las categorías', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral')
  await page.getByText('Capas', { exact: true }).click()
  const capas = page.getByRole('group', { name: 'Capas visuales' })
  // Abre en z13: regiones se ve; lo demás, al acercar.
  await expect(capas.getByText('Regiones / Zonas', { exact: true })).toBeVisible()
  await expect(capas.locator('label').filter({ hasText: 'Regiones / Zonas' })).not.toContainText('se ve al')
  for (const capa of ['Colonias', 'Manzanas', 'Nombres de calles', 'Lotes / Casas']) {
    await expect(capas.locator('label').filter({ hasText: capa })).toContainText('(se ve al acercar)')
  }
  const muestra = page.getByRole('list', { name: 'Simbología del mapa' }).getByText('Colonia', { exact: true }).locator('span span')
  const color = await muestra.evaluate((el) => getComputedStyle(el).borderTopColor)
  await page.getByRole('button', { name: 'Satelital' }).click()
  await expect(muestra).not.toHaveCSS('border-top-color', color)
  for (const categoria of ['Casa', 'Edificio', 'Comercio', 'Industria', 'Público', 'Escuela', 'En obra', 'Baldío']) {
    await expect(page.getByRole('listitem').filter({ hasText: new RegExp(`^${categoria}$`) })).toBeVisible()
  }
})

test('#1000 · el visor enciende el valor del suelo y los servicios básicos por calle, con su leyenda', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  const pedidas: string[] = []
  await page.route('**/martin/**', (r) => {
    pedidas.push(new URL(r.request().url()).pathname)
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/visor-catastral')
  await page.getByText('Capas', { exact: true }).click()
  const valor = page.getByRole('checkbox', { name: /Valor del suelo por calle/ })
  const servicios = page.getByRole('checkbox', { name: /Servicios básicos por calle/ })
  // Apagadas al abrir, para no tapar el plano.
  await expect(valor).not.toBeChecked()
  await expect(servicios).not.toBeChecked()
  await valor.check()
  await expect(page.getByText(/Valor del suelo: más intenso entre más alto/)).toBeVisible()
  await servicios.check()
  await expect(page.getByText(/rojo con 0 o 1, dorado con 2 o 3 y verde con los 4/)).toBeVisible()
  await expect.poll(() => pedidas.some((r) => r.includes('/valores_calle/'))).toBe(true)
})
