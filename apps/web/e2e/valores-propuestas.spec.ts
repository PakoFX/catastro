import { expect, test, type Page } from '@playwright/test'

// #696: en Zonas y valores, la colonia y la región se eligen con buscador y la manzana nueva se importa con vista previa.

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
})

test('#696 · la manzana nueva se importa con un botón y vista previa antes de proponerla', async ({ page }) => {
  await simular(page)
  await page.goto('/personal/valores')
  await expect(page.getByRole('button', { name: 'Proponer manzana' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Importar manzana (KML o CSV)' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Importar manzana' })
  await dialogo.getByLabel('O pega el cuadro de construcción').fill('x,y\n344600,2006360\n344640,2006360\n344640,2006400\n344600,2006400')
  await dialogo.getByRole('button', { name: 'Usar este trazo' }).click()
  await expect(dialogo).toBeHidden()
  await page.getByRole('button', { name: 'Proponer manzana' }).click()
  const nueva = page.getByRole('dialog', { name: 'Nueva manzana' })
  await expect(nueva.getByText('Polígono de 4 vértices. La región se deduce del polígono.')).toBeVisible()
  // Ya no se elige la región entre 150: la API la deduce del polígono.
  await expect(nueva.getByRole('combobox', { name: 'Región' })).toHaveCount(0)
  let enviada: Record<string, unknown> | undefined
  await page.route('**/api/v1/valores/propuestas', (r) => {
    if (r.request().method() !== 'POST') return r.fallback()
    enviada = r.request().postDataJSON()
    return r.fulfill({ status: 201, json: { id: 9, tipo: 'manzana', descripcion: 'Manzana 007 en Región 01-001', motivo: 'Manzana nueva', desde: '2026-12-11', afectados: 0, estado: 'por_autorizar', mia: true, anulable: false } })
  })
  await nueva.getByLabel('Número').fill('7')
  await nueva.getByLabel('Motivo').fill('Manzana nueva')
  await nueva.getByRole('button', { name: 'Proponer' }).click()
  await expect(nueva).toBeHidden()
  expect(enviada).toMatchObject({ tipo: 'manzana', objetivo: null, numero: 7 })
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
