import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// KAT-12 (#194): ancho por tipo de pantalla, errores con reintento, vacíos y contraste en las pantallas del personal.

const permisos = [
  'usuario:ver:todos', 'usuario:crear:personal', 'rol:editar:todos', 'catalogo:ver:todos', 'catalogo:editar:todos', 'tarifa:ver:todos', 'tarifa:editar:todos',
  'bitacora:ver:todos', 'sistema:ver:todos', 'estadistica:ver:todos', 'identidad:validar:todos', 'tramite:ver:todos', 'predio:ver:todos', 'predio:trazar:ot',
  'valor:ver:todos', 'valor:proponer:todos', 'pago:conciliar:todos', 'webhook:ver:todos',
]
const DATOS = ['', '/bandeja', '/bitacora', '/catalogos', '/conciliacion', '/estadisticas', '/identidades', '/ordenes', '/roles', '/tarifas', '/trabajos', '/usuarios', '/valores', '/webhooks']

const catalogos = {
  elementos: [
    { clave: 'dia_inhabil', nombre: 'Días inhábiles', registros: 12 },
    { clave: 'tipo_documento', nombre: 'Tipos de documento', registros: 9 },
    { clave: 'tarifa', nombre: 'Tarifas', registros: 20 },
  ],
  total: 3,
}
const diasInhabiles = { clave: 'dia_inhabil', nombre: 'Días inhábiles', columnas: ['fecha', 'motivo'], elementos: [['2026-12-25', 'Navidad']], total: 1 }
const roles = {
  elementos: [{ clave: 'GES', nombre: 'Gestor', descripcion: 'Revisa trámites', sistema: true, base: 'GES', usuarios: 2, permisos: [{ permiso: 'tramite:ver:todos', descripcion: 'Ver trámites' }] }],
  total: 1,
}
const identidades = [{ usuario_id: 7, nombre: 'DEMO CIU', identificador: 'XAXX010101HNEXXXA4', tipo_persona: 'fisica', correo: 'ciu@demo.catastro.example', estado: 'en_revision', enviada_en: null }]
const servicios = (colonias: object[]) => ({
  predios: colonias.length * 10,
  total_servicios: 9,
  umbral: 5,
  calles_bajo_umbral: 0,
  cobertura: ['Agua potable', 'Drenaje', 'Alumbrado', 'Pavimento'].map((nombre, i) => ({ servicio: `s${i}`, nombre, porcentaje: 50 })),
  colonias,
  calles: [],
})
const centro = { colonia_id: 12, colonia: 'Centro', predios: 10, porcentajes: [90, 80, 70, 60] }

const problema = (status: number) => ({ status, contentType: 'application/problem+json', json: { type: 'error-prueba', status, title: 'Error al consultar' } })

/** Todo responde 500 menos la sesión y lo que cada prueba agregue después. */
async function conErrores(page: Page) {
  await page.route('**/api/v1/**', (r) => r.fulfill(problema(500)))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', nombre: 'Demo ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos } }))
}

const conTema = (page: Page, tema: 'claro' | 'oscuro') =>
  page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)

async function revisar(page: Page) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).exclude('.maplibregl-canvas').analyze()
  const resumen = r.violations.map((v) => `${v.id}: ${v.help}\n  ${v.nodes.map((n) => n.target.join(' ')).join('\n  ')}`)
  expect(resumen, resumen.join('\n')).toEqual([])
}

test('KAT-12 · las pantallas de datos miden lo mismo (1920 px en escritorio, 360 en teléfono) y no se desbordan', async ({ page, isMobile }) => {
  test.slow()
  await conErrores(page)
  await page.setViewportSize({ width: isMobile ? 360 : 1920, height: 900 })
  const anchos: Record<string, number> = {}
  for (const ruta of DATOS) {
    await page.goto(`/personal${ruta}`)
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible({ timeout: 15_000 })
    anchos[ruta] = await page.locator('#contenido > div').first().evaluate((d) => Math.round(d.getBoundingClientRect().width))
    expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth), ruta).toBeLessThanOrEqual(0)
  }
  expect(new Set(Object.values(anchos)).size, JSON.stringify(anchos)).toBe(1)
})

for (const [ruta, endpoint, datos, listo] of [
  ['/catalogos', '**/api/v1/catalogos', catalogos, /^Tipos de documento/],
  ['/roles', '**/api/v1/roles', roles, 'Gestor · 2 usuarios'],
  ['/identidades', '**/api/v1/identidades**', identidades, 'DEMO CIU'],
  ['/estadisticas', '**/api/v1/estadisticas/servicios**', servicios([centro]), 'Centro'],
] as const) {
  test(`KAT-12 · /personal${ruta} dice que falló y deja reintentar`, async ({ page }) => {
    await conErrores(page)
    let falla = true
    await page.route(endpoint, (r) => r.fulfill(falla ? problema(500) : { json: datos }))
    await page.goto(`/personal${ruta}`)
    const reintentar = page.getByRole('button', { name: 'Reintentar' })
    await expect(reintentar.first()).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('alert').filter({ hasText: 'Error al consultar' }).first()).toBeVisible()
    falla = false
    await sinBrincos(page, { titulo: page.getByRole('heading', { level: 1 }) }, async () => {
      await reintentar.first().click()
      await expect(page.getByText(listo, { exact: true }).first()).toBeVisible()
    })
  })
}

test('KAT-12 · una orden que no carga deja reintentar y volver a la lista', async ({ page }) => {
  await conErrores(page)
  await page.goto('/personal/ordenes/5')
  await expect(page.getByRole('button', { name: 'Reintentar' })).toBeVisible({ timeout: 15_000 })
  await expect(page.locator('#contenido').getByRole('link', { name: 'Órdenes de trabajo' })).toBeVisible()
})

test('KAT-12 · la cobertura sin colonias lo dice y la leyenda del mapa cabe en teléfono', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 900 })
  await conErrores(page)
  await page.route('**/api/v1/estadisticas/servicios**', (r) => r.fulfill({ json: servicios([]) }))
  await page.goto('/personal/estadisticas')
  const cobertura = page.getByRole('region', { name: 'Cobertura por colonia', exact: true })
  await expect(cobertura.getByText('No hay predios con ese filtro.')).toBeVisible({ timeout: 15_000 })
  const cero = await page.getByText('0 %100 %').boundingBox()
  expect(cero!.height).toBeLessThan(30)
  expect(cero!.x + cero!.width).toBeLessThanOrEqual(360)
})

for (const tema of ['claro', 'oscuro'] as const) {
  test(`KAT-12 · accesibilidad de catálogos, roles, identidades y estadísticas, tema ${tema}`, async ({ page }) => {
    test.slow()
    await conTema(page, tema)
    await conErrores(page)
    await page.route('**/api/v1/catalogos', (r) => r.fulfill({ json: catalogos }))
    await page.route('**/api/v1/catalogos/dia_inhabil**', (r) => r.fulfill({ json: diasInhabiles }))
    await page.route('**/api/v1/roles', (r) => r.fulfill({ json: roles }))
    await page.route('**/api/v1/identidades**', (r) => r.fulfill({ json: identidades }))
    await page.route('**/api/v1/estadisticas/servicios**', (r) => r.fulfill({ json: servicios([centro]) }))
    for (const [ruta, listo] of [['/catalogos', 'Navidad'], ['/roles', 'Gestor · 2 usuarios'], ['/identidades', 'DEMO CIU'], ['/estadisticas', 'Centro']] as const) {
      await page.goto(`/personal${ruta}`)
      await expect(page.getByText(listo, { exact: true }).first()).toBeVisible({ timeout: 15_000 })
      await revisar(page)
    }
  })
}
