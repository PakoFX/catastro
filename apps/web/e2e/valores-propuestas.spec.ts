import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const gestor = { rol: 'GES', nombre: 'Demo Gestor', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['valor:proponer:todos'] }
const colonias = Array.from({ length: 150 }, (_, i) => ({ id: i + 1, nombre: `Colonia ${String(i + 1).padStart(3, '0')} · 96400`, detalle: null }))
colonias[120] = { id: 121, nombre: 'Magnolias · 96536', detalle: null }

async function simular(page: Page) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/valores/catalogo', (r) =>
    r.fulfill({ json: { colonias, tipologias: [], regiones: [{ id: 9, nombre: 'Región 01-001', detalle: 'urbana' }], servicios: [] } }),
  )
}

test('#696 · la colonia del valor de suelo se busca escribiendo', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/valores/suelo')
  await page.getByRole('combobox', { name: 'Colonia' }).click()
  await page.getByRole('searchbox', { name: 'Buscar colonia' }).fill('magno')
  await expect(page.getByRole('option')).toHaveCount(1)
  await page.getByRole('option', { name: /Magnolias/ }).click()
  await expect(page.getByRole('combobox', { name: 'Colonia: Magnolias · 96536' })).toBeVisible()
})

test('RF-VAL-01 · valor de suelo, zona y servicio llevan a un mapa; el valor de construcción sigue en su diálogo', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/valores')
  for (const [boton, ruta, titulo, mapa] of [
    ['Valor de suelo', 'suelo', 'Valor de suelo', 'colonia'],
    ['Zona', 'zona', 'Zona de una región', 'región'],
    ['Servicio', 'servicio', 'Servicio de una colonia', 'colonia'],
  ] as const) {
    await page.getByRole('link', { name: boton, exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/personal/valores/${ruta}$`))
    await expect(page.getByRole('heading', { level: 1, name: titulo })).toBeVisible()
    await expect(page.getByRole('img', { name: new RegExp(`Mapa para elegir la ${mapa}`) })).toBeVisible()
    await page.getByRole('link', { name: /Regresar/ }).click()
    await expect(page).toHaveURL(/\/personal\/valores$/)
  }
  await page.getByRole('button', { name: 'Valor de construcción' }).click()
  await expect(page.getByRole('dialog', { name: 'Valor de construcción' })).toBeVisible()
})

test('RF-VAL-01 · en el mapa se propone el valor de suelo de la colonia elegida y regresa a la lista', async ({ page }) => {
  await simular(page)
  let enviado: unknown
  await page.route('**/api/v1/valores/propuestas', (r) => {
    if (r.request().method() !== 'POST') return r.fallback()
    enviado = r.request().postDataJSON()
    return r.fulfill({ status: 201, json: { id: 3, tipo: 'suelo', descripcion: 'Suelo de Magnolias', motivo: 'Actualización', desde: '2027-01-01', afectados: 42, estado: 'por_autorizar', mia: true, anulable: false } })
  })
  await page.goto('/personal/valores/suelo')
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page.getByText('Elige un lugar en el mapa o en la lista')).toBeVisible()
  await page.getByRole('combobox', { name: 'Colonia' }).click()
  await page.getByRole('searchbox', { name: 'Buscar colonia' }).fill('magno')
  await page.getByRole('option', { name: /Magnolias/ }).click()
  await page.getByLabel('Valor por m²').fill('850')
  await page.getByLabel('Vale desde').fill('2027-01-01')
  await page.getByLabel('Motivo').fill('Actualización anual')
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)
  await expect(page.getByText('Propuesta enviada: cambia 42 predios')).toBeVisible()
  expect(enviado).toMatchObject({ tipo: 'suelo', objetivo: 121, valor_m2: '850', desde: '2027-01-01', motivo: 'Actualización anual' })
  expect(enviado).not.toHaveProperty('tramo')
})

function varint(n: number): number[] {
  const out: number[] = []
  let v = n >>> 0
  while (v >= 0x80) {
    out.push((v & 0x7f) | 0x80)
    v >>>= 7
  }
  out.push(v)
  return out
}

const zigzag = (n: number) => ((n << 1) ^ (n >> 31)) >>> 0
const campoBytes = (campo: number, bytes: number[]) => [...varint((campo << 3) | 2), ...varint(bytes.length), ...bytes]
const campoVarint = (campo: number, valor: number) => [...varint(campo << 3), ...varint(valor)]
const utf8 = (texto: string) => Array.from(new TextEncoder().encode(texto))

function valorDouble(n: number): number[] {
  const buf = new ArrayBuffer(8)
  new DataView(buf).setFloat64(0, n, true)
  return [0x19, ...new Uint8Array(buf)]
}

/** Tesela MVT v2 mínima de la capa `valores_calle` con una malla horizontal para que cualquier clic a zoom >= 14 toque el tramo. */
function teselaValoresCalle(tramo: {
  tramoId: number
  calleId: number
  coloniaId: number
  nombre: string
  colonia: string
  valorM2: number
}): Buffer {
  const geom: number[] = []
  let cx = 0
  let cy = 0
  for (let y = 64; y < 4096; y += 64) {
    geom.push(9, zigzag(0 - cx), zigzag(y - cy))
    cx = 0
    cy = y
    geom.push(10, zigzag(4096 - cx), zigzag(0))
    cx = 4096
  }
  const geometria = geom.flatMap(varint)
  const claves = ['nombre', 'colonia', 'valor_m2', 'calle_id', 'colonia_id']
  const valores = [
    campoBytes(1, utf8(tramo.nombre)),
    campoBytes(1, utf8(tramo.colonia)),
    valorDouble(tramo.valorM2),
    campoVarint(4, tramo.calleId),
    campoVarint(4, tramo.coloniaId),
  ]
  const tags = [0, 0, 1, 1, 2, 2, 3, 3, 4, 4].flatMap(varint)
  const feature = [
    ...campoVarint(1, tramo.tramoId),
    ...campoBytes(2, tags),
    ...campoVarint(3, 2),
    ...campoBytes(4, geometria),
  ]
  const layer = [
    ...campoVarint(15, 2),
    ...campoBytes(1, utf8('valores_calle')),
    ...campoBytes(2, feature),
    ...claves.flatMap((k) => campoBytes(3, utf8(k))),
    ...valores.flatMap((v) => campoBytes(4, v)),
    ...campoVarint(5, 4096),
  ]
  return Buffer.from(campoBytes(3, layer))
}

test('RF-VAL-01 · en modo «Una calle» elige una calle en el mapa y envía el tramo', async ({ page }, info) => {
  if (info.project.name === 'telefono') test.slow()
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await simular(page)
  const tesela = teselaValoresCalle({ tramoId: 456, calleId: 77, coloniaId: 121, nombre: 'Juárez', colonia: 'Centro', valorM2: 950 })
  await page.route('**/martin/valores_calle/**', (r) =>
    r.fulfill({ status: 200, contentType: 'application/x-protobuf', body: tesela }),
  )
  let enviado: unknown
  await page.route('**/api/v1/valores/propuestas', (r) => {
    if (r.request().method() !== 'POST') return r.fallback()
    enviado = r.request().postDataJSON()
    return r.fulfill({
      status: 201,
      json: {
        id: 15,
        tipo: 'suelo',
        descripcion: 'Suelo en la calle Juárez en la colonia Centro: $1,250.00 por m²',
        motivo: 'Revaluación de calle Juárez',
        desde: '2027-01-01',
        afectados: 14,
        estado: 'por_autorizar',
        mia: true,
        anulable: false,
      },
    })
  })

  await page.goto('/personal/valores/suelo')
  await page.getByRole('radio', { name: 'Una calle' }).check()
  await expect(page.getByRole('combobox', { name: 'Colonia' })).toHaveCount(0)
  const mapa = page.getByRole('img', { name: /Mapa para elegir la calle/ })
  await expect(mapa).toBeVisible()
  await expect(page.getByText('Acércate para ver las calles')).toBeVisible()

  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page.getByText('Elige una calle en el mapa')).toBeVisible()

  // Primer clic acerca el mapa a zoom >= 14; al cargarse la tesela, el siguiente clic elige el tramo.
  await expect(async () => {
    await mapa.click()
    await expect(page.getByText('Calle Juárez · colonia Centro')).toBeVisible({ timeout: 1_000 })
  }).toPass({ timeout: 15_000 })
  await expect(page.getByText('Acércate para ver las calles')).toBeHidden()
  await expect(page.getByText('Calle: Juárez · Centro')).toBeVisible()
  await expect(page.getByText('Valor vigente: $950.00 por m² · 1 tramo')).toBeVisible()
  // #1206: con la calle elegida ya no se busca; «Cambiar de calle» la quita y vuelve el buscador.
  await expect(page.getByLabel('Buscar la calle por su nombre')).toHaveCount(0)
  await page.getByRole('button', { name: 'Cambiar de calle' }).click()
  await expect(page.getByLabel('Buscar la calle por su nombre')).toBeVisible()
  await expect(page.getByText('Valor vigente: $950.00 por m² · 1 tramo')).toHaveCount(0)
  await expect(async () => {
    await mapa.click()
    await expect(page.getByText('Calle Juárez · colonia Centro')).toBeVisible({ timeout: 1_000 })
  }).toPass({ timeout: 15_000 })
  await expect(page.getByLabel('Buscar la calle por su nombre')).toHaveCount(0)

  await page.getByLabel('Valor por m²').fill('1250')
  await page.getByLabel('Vale desde').fill('2027-01-01')
  await page.getByLabel('Motivo').fill('Revaluación de calle Juárez')
  await page.getByRole('button', { name: 'Proponer' }).click()

  await expect(page).toHaveURL(/\/personal\/valores$/)
  await expect(page.getByText('Propuesta enviada: cambia 14 predios')).toBeVisible()
  expect(enviado).toMatchObject({
    tipo: 'suelo',
    objetivo: null,
    tramo: 456,
    valor_m2: '1250',
    desde: '2027-01-01',
    motivo: 'Revaluación de calle Juárez',
  })
})

test('RF-VAL-01 · en el mapa se propone la zona de la región y el servicio de la colonia', async ({ page }) => {
  await simular(page)
  await page.route('**/api/v1/valores/catalogo', (r) =>
    r.fulfill({ json: { colonias, tipologias: [], regiones: [{ id: 9, nombre: 'Región 01-001', detalle: 'urbana' }], servicios: ['agua_potable'] } }),
  )
  const enviados: unknown[] = []
  await page.route('**/api/v1/valores/propuestas', (r) => {
    if (r.request().method() !== 'POST') return r.fallback()
    enviados.push(r.request().postDataJSON())
    return r.fulfill({ status: 201, json: { id: 4, tipo: 'zona', descripcion: 'x', motivo: 'x', desde: '2026-12-16', afectados: 5, estado: 'por_autorizar', mia: true, anulable: false } })
  })

  await page.goto('/personal/valores/zona')
  await page.getByRole('combobox', { name: 'Región' }).click()
  await page.getByRole('option', { name: 'Región 01-001' }).click()
  await expect(page.getByText('Hoy es zona urbana.')).toBeVisible()
  await page.getByRole('combobox', { name: 'Zona' }).click()
  await page.getByRole('option', { name: 'Suburbana' }).click()
  await page.getByLabel('Motivo').fill('Crecimiento de la mancha urbana')
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)

  await page.goto('/personal/valores/servicio')
  await page.getByRole('combobox', { name: 'Colonia' }).click()
  await page.getByRole('searchbox', { name: 'Buscar colonia' }).fill('magno')
  await page.getByRole('option', { name: /Magnolias/ }).click()
  await page.getByRole('combobox', { name: 'Servicio' }).click()
  await page.getByRole('option', { name: 'agua potable' }).click()
  await page.getByRole('combobox', { name: '¿Lo tiene?' }).click()
  await page.getByRole('option', { name: 'Sí' }).click()
  await page.getByLabel('Motivo').fill('Ya llegó la red de agua')
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)

  expect(enviados).toMatchObject([
    { tipo: 'zona', objetivo: 9, tipo_zona: 'suburbana', motivo: 'Crecimiento de la mancha urbana' },
    { tipo: 'servicio', objetivo: 121, servicio: 'agua_potable', disponible: true, motivo: 'Ya llegó la red de agua' },
  ])
})

test('RF-VAL-01 · el Director no entra a proponer en el mapa', async ({ page }) => {
  await simular(page)
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...gestor, rol: 'DIR', nombre: 'Demo Director', permisos: ['valor:autorizar:todos'] } }))
  await page.goto('/personal/valores/suelo')
  await expect(page.getByRole('img', { name: /Mapa para elegir/ })).toHaveCount(0)
  await page.goto('/personal/valores/manzana-nueva')
  await expect(page).toHaveURL(/\/error\/403$/)
})

test('RF-VAL-01 · crear una manzana sin orden a pantalla completa, importar KML y elegir región', async ({ page }) => {
  test.slow()
  await simular(page)
  await page.route('**/api/v1/valores/regiones-manzana?**', (r) => {
    const punto = new URL(r.request().url()).searchParams
    expect(Number(punto.get('lon'))).toBeCloseTo(-94.4585, 5)
    expect(Number(punto.get('lat'))).toBeCloseTo(18.1453, 5)
    return r.fulfill({ json: [
      { id: 9, nombre: 'Región 01-01', distancia_m: 0, siguiente_numero: 2, ocupados: [1] },
      { id: 12, nombre: 'Región 01-02', distancia_m: 45, siguiente_numero: 7, ocupados: [6] },
    ] })
  })
  let enviada: unknown
  await page.route('**/api/v1/valores/propuestas-manzana', (r) => {
    enviada = r.request().postDataJSON()
    return r.fulfill({ status: 201, json: { id: 9, tipo: 'manzana', descripcion: 'Manzana 007 en Región 01-02', motivo: 'Manzana nueva', desde: '2026-12-11', afectados: 0, estado: 'por_autorizar', mia: true, anulable: false } })
  })
  await page.goto('/personal/valores')
  const menu = page.getByRole('navigation', { name: 'Secciones' })
  await expect(menu).toBeVisible()
  await page.getByRole('link', { name: 'Crear manzana nueva' }).click()
  await expect(page).toHaveURL(/\/personal\/valores\/manzana-nueva$/)
  await expect(menu).toHaveCount(0)
  await expect(page.getByRole('banner')).toHaveCount(0)
  const regreso = page.getByRole('link', { name: 'Regresar a Zonas y valores' })
  await expect(regreso).toBeVisible()
  await expect(page.getByRole('button', { name: 'Trazar polígono' })).toBeVisible()
  await page.getByRole('button', { name: 'Importar manzana' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Importar manzana' })
  await dialogo.locator('input[type="file"]').setInputFiles('e2e/archivos/manzana.kml')
  await dialogo.getByRole('button', { name: 'Usar este trazo' }).click()
  await expect(dialogo).toBeHidden()
  await expect(page.getByText('Coordenadas (4 vértices)')).toBeVisible()
  await expect(page.getByRole('radio', { name: '002 · siguiente libre' })).toBeChecked()
  const borrar = page.getByRole('button', { name: 'Borrar', exact: true })
  await sinBrincos(page, { regreso }, async () => {
    await borrar.click()
    await expect(page.getByText('Completa el trazo para elegir la región.')).toBeVisible()
    await page.getByRole('button', { name: 'Deshacer' }).click()
    await expect(page.getByRole('radio', { name: '002 · siguiente libre' })).toBeChecked()
  })
  await page.getByRole('radio', { name: 'Otra región' }).check()
  await page.getByRole('combobox').click()
  await page.getByRole('option', { name: /Región 01-02/ }).click()
  await expect(page.getByRole('radio', { name: '007 · siguiente libre' })).toBeChecked()
  await page.getByRole('radio', { name: 'Ampliar esta región para cubrir la manzana' }).check()
  await page.getByLabel('Motivo').fill('Manzana nueva')
  const axe = await new AxeBuilder({ page }).include('aside').withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(axe.violations.map((v) => v.id)).toEqual([])
  await page.getByRole('button', { name: 'Enviar propuesta' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)
  await expect(menu).toBeVisible()
  expect(enviada).toEqual({
    objetivo: 12, numero: 7, region: 'ampliar', motivo: 'Manzana nueva',
    poligono: [[-94.4587, 18.1451], [-94.4583, 18.1451], [-94.4583, 18.1455], [-94.4587, 18.1455]],
  })
})

const director = { rol: 'DIR', nombre: 'Demo Director', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['valor:autorizar:todos'] }
const futura = {
  id: 12, tipo: 'suelo', descripcion: 'Suelo en la colonia Centro: $2,500.00 por m²', motivo: 'Estudio de mercado', desde: '2027-01-01',
  afectados: 320, estado: 'aprobada', motivo_decision: null, mia: false, propuesta_en: '2026-12-01T10:00:00-06:00', anulable: true,
}

test('#696 · el Director anula un valor aprobado que aún no entra en vigor', async ({ page }) => {
  let actual: object = futura
  let anulacion: unknown
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({ json: [actual] }))
  await page.route('**/api/v1/valores/propuestas/12/anulacion', (r) => {
    anulacion = r.request().postDataJSON()
    actual = { ...futura, estado: 'anulada', anulable: false, motivo_decision: 'Se capturó mal el valor' }
    return r.fulfill({ json: actual })
  })
  await page.goto('/personal/valores')
  const fila = page.getByRole('row').filter({ hasText: 'colonia Centro' })
  await fila.getByRole('button', { name: 'Anular' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo).toContainText('Aún no entra en vigor')
  await dialogo.getByRole('textbox').fill('Se capturó mal el valor')
  await dialogo.getByRole('button', { name: 'Anular' }).click()
  await expect.poll(() => anulacion).toEqual({ motivo: 'Se capturó mal el valor' })
  await expect(fila.getByText('Anulada')).toBeVisible()
  await expect(fila.getByText('Director: Se capturó mal el valor')).toBeVisible()
  await expect(fila.getByRole('button', { name: 'Anular' })).toHaveCount(0)
})

test('RF-VAL-01 · el Director distingue en Zonas y valores una propuesta por calle de una por colonia', async ({ page }) => {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: director }))
  await page.route('**/api/v1/valores/propuestas**', (r) =>
    r.fulfill({
      json: [
        {
          id: 16,
          tipo: 'suelo',
          descripcion: 'Suelo en la calle Juárez en la colonia Centro: $1,250.00 por m²',
          motivo: 'Obra de pavimentación',
          desde: '2027-01-01',
          afectados: 14,
          estado: 'por_autorizar',
          motivo_decision: null,
          actual: '$950.00 por m²',
          mia: false,
          propuesta_en: '2026-12-10T10:00:00-06:00',
          propuesta_por: 'Demo Gestor',
          anulable: false,
        },
        futura,
      ],
    }),
  )
  await page.goto('/personal/valores')
  await expect(page.getByRole('row').filter({ hasText: 'la calle Juárez en la colonia Centro' })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'Suelo en la colonia Centro: $2,500.00 por m²' })).toBeVisible()
})

// #1210: el Gestor corrige lo que el Director le devolvió y lo propone de nuevo, sin llenar todo otra vez.
const devuelta = (extra: Record<string, unknown>) => ({
  id: 7,
  tipo: 'suelo',
  descripcion: 'Suelo en la colonia Magnolias: $250.50 por m²',
  motivo: 'Estudio de mercado',
  desde: '2026-01-02',
  afectados: 12,
  estado: 'devuelta',
  motivo_decision: 'Falta el estudio de mercado',
  mia: true,
  anulable: false,
  propuesta_en: '2026-12-16T10:00:00Z',
  correccion: { objetivo: 121, valor_m2: '250.50', tipo_zona: null, servicio: null, disponible: null, calle: null },
  ...extra,
})

async function simularDevuelta(page: Page, propuesta: Record<string, unknown>) {
  await simular(page)
  await page.route('**/api/v1/valores/catalogo', (r) =>
    r.fulfill({ json: { colonias, tipologias: [{ id: 3, nombre: 'Habitacional media', detalle: '5200.00' }], regiones: [], servicios: [] } }),
  )
  const enviados: Record<string, unknown>[] = []
  await page.route('**/api/v1/valores/propuestas**', (r) => {
    if (r.request().method() === 'POST') {
      enviados.push(r.request().postDataJSON())
      return r.fulfill({ status: 201, json: { ...propuesta, id: 8, estado: 'por_autorizar', correccion: null } })
    }
    return r.fulfill({ json: [propuesta] })
  })
  return enviados
}

test('#1210 · el Gestor corrige el valor de suelo devuelto en el mapa con todo ya lleno', async ({ page }) => {
  const enviados = await simularDevuelta(page, devuelta({}))
  await page.goto('/personal/valores')
  await page.getByRole('link', { name: 'Corregir y proponer de nuevo' }).click()
  await expect(page).toHaveURL(/\/personal\/valores\/suelo\?corregir=7$/)
  await expect(page.getByRole('heading', { level: 1, name: 'Corregir: valor de suelo' })).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'El Director la devolvió: Falta el estudio de mercado' })).toBeVisible()
  await expect(page.getByRole('combobox', { name: 'Colonia: Magnolias · 96536' })).toBeVisible()
  await expect(page.getByLabel('Valor por m²')).toHaveValue('250.50')
  await expect(page.getByLabel('Motivo')).toHaveValue('Estudio de mercado')
  // La fecha original ya pasó: se propone desde hoy.
  await expect(page.getByLabel('Vale desde')).not.toHaveValue('2026-01-02')
  await page.getByLabel('Valor por m²').fill('260')
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)
  expect(enviados).toMatchObject([{ tipo: 'suelo', objetivo: 121, valor_m2: '260', motivo: 'Estudio de mercado' }])
})

test('#1210 · el valor de suelo por calle devuelto vuelve con su calle elegida', async ({ page }) => {
  const calle = { tramo: 55, calle_id: 4, colonia_id: 121, nombre: 'Las Barrillas', colonia: 'Magnolias', valor_min: '100.00', valor_max: '100.00', tramos: 3, caja: [-94.5, 18.1, -94.49, 18.11] }
  const enviados = await simularDevuelta(page, devuelta({ correccion: { objetivo: 121, valor_m2: '300', tipo_zona: null, servicio: null, disponible: null, calle } }))
  await page.goto('/personal/valores/suelo?corregir=7')
  await expect(page.getByRole('radio', { name: 'Una calle' })).toBeChecked()
  await expect(page.getByText('Calle Las Barrillas · colonia Magnolias')).toBeVisible()
  await page.getByRole('button', { name: 'Proponer' }).click()
  await expect(page).toHaveURL(/\/personal\/valores$/)
  expect(enviados).toMatchObject([{ tipo: 'suelo', objetivo: null, tramo: 55, valor_m2: '300' }])
})

test('#1210 · el valor de construcción devuelto se corrige en su diálogo', async ({ page }) => {
  const enviados = await simularDevuelta(
    page,
    devuelta({ tipo: 'construccion', descripcion: 'Construcción Habitacional media: $5,500.00 por m²', desde: '2099-01-01', correccion: { objetivo: 3, valor_m2: '5500', tipo_zona: null, servicio: null, disponible: null, calle: null } }),
  )
  await page.goto('/personal/valores')
  await page.getByRole('button', { name: 'Corregir y proponer de nuevo' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Corregir el valor de construcción' })
  await expect(dialogo.getByText('El Director la devolvió: Falta el estudio de mercado')).toBeVisible()
  await expect(dialogo.getByLabel('Valor por m²')).toHaveValue('5500')
  await expect(dialogo.getByLabel('Vale desde')).toHaveValue('2099-01-01')
  await dialogo.getByLabel('Valor por m²').fill('5400')
  await dialogo.getByRole('button', { name: 'Proponer' }).click()
  await expect(dialogo).toBeHidden()
  expect(enviados).toMatchObject([{ tipo: 'construccion', objetivo: 3, valor_m2: '5400', desde: '2099-01-01', motivo: 'Estudio de mercado' }])
})

test('#1210 · sin «correccion» (otra persona o el Director) no se ofrece corregir', async ({ page }) => {
  await simularDevuelta(page, devuelta({ mia: false, correccion: null }))
  await page.goto('/personal/valores')
  await expect(page.getByText('Director: Falta el estudio de mercado')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Corregir y proponer de nuevo' })).toHaveCount(0)
})
