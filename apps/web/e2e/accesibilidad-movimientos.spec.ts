import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// EQ-3 (área 4): accesibilidad (WCAG 2.1 AA con axe) en los dos temas de lo que se agregó después de #123: el aviso de
// oposición y el diálogo «Vincular un predio» (sugerencias y revisión por nombre) en Mis predios, y en Personal →
// Órdenes las tablas de cambios de clasificación y de vinculaciones por nombre. API simulada (page.route).

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios', 'predio:vincular:propios'] }
const gestor = { rol: 'GES', nombre: 'Demo Gestor', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['movimiento:abrir:exento', 'identidad:validar:todos'] }
const director = { rol: 'DIR', nombre: 'Demo Director', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['movimiento:autorizar:exento'] }
const A = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const CLAVE = '0104000010100100700001'
const mio = {
  uuid: A,
  clave: CLAVE,
  colonia: 'Centro',
  calle_frente: 'Hidalgo',
  numero_postal: '12',
  estado: 'activo',
  superficie_m2: '123.00',
  al_corriente: true,
  propio: true,
  cedula_folio: null,
  cedula_vence: null,
}
const ficha = {
  ...mio,
  codigo_postal: '96400',
  exento: false,
  manzana: '001',
  region: '001',
  saldo_predial: '0.00',
  superficie_calc_m2: '91.00',
  tipo_predio: 'urbano',
  tipo_registro: 'escritura',
  titular: 'DEMO CIU',
  uso: 'habitacional',
  valor_autorizado: true,
  valor_suelo_m2: '1500.00',
  zona: '01',
}
const porNombre = (extra: object = {}) => ({
  id: 3,
  estado: 'pendiente',
  colonia: 'Centro',
  tipo_predio: 'urbano',
  termina_en: '0008',
  creada_en: '2026-12-10T10:00:00-06:00',
  motivo: null,
  predio: null,
  clave: null,
  cuenta_nombre: null,
  cuenta_curp: null,
  cuenta_correo: null,
  dueno_nombre: null,
  dueno_curp: null,
  ...extra,
})
const propuesta = (extra: object = {}) => ({
  id: 7,
  predio: A,
  clave: CLAVE,
  anterior: 'privado',
  nueva: 'institucion',
  motivo: 'Es la primaria federal de la colonia',
  estado: 'por_autorizar',
  motivo_decision: null,
  mia: false,
  propuesta_en: '2026-12-09T10:00:00-06:00',
  ...extra,
})

async function simularMisPredios(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [mio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) =>
    r.fulfill({
      json: [
        { clave: '0104000010100100700002', comprador: 'Juan P. L.', folio: 'CAT-2026-000045', opuesta: false, plazo: '2026-12-30', vecino: false },
        { clave: '0104000010100100700003', comprador: null, folio: 'CAT-2026-000046', opuesta: false, plazo: '2026-12-30', vecino: true },
      ],
    }),
  )
  await page.route(`**/api/v1/predios/${A}`, (r) => r.fulfill({ json: ficha }))
  await page.route('**/api/v1/predios/vincular/sugerencias', (r) =>
    r.fulfill({ json: { identificador: 'LOOA531113HTCPBN07', predios: [{ colonia: 'Centro', tipo_predio: 'urbano', termina_en: '0008' }] } }),
  )
  await page.route('**/api/v1/predios/vinculaciones', (r) =>
    r.fulfill({ json: [porNombre({ estado: 'rechazada', motivo: 'La INE no corresponde al dueño' })] }),
  )
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

async function simularOrdenes(page: Page, sesion: object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/ordenes-trabajo', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/predios/clasificaciones', (r) =>
    r.fulfill({ json: [propuesta(), propuesta({ id: 8, nueva: 'ejido', estado: 'rechazada', motivo_decision: 'No hay acta de la asamblea' })] }),
  )
  await page.route('**/api/v1/predios/vinculaciones', (r) =>
    r.fulfill({
      json: [
        porNombre({
          predio: A,
          clave: CLAVE,
          cuenta_nombre: 'Juan Pérez López',
          cuenta_curp: 'PELJ800101HVZRPN09',
          cuenta_correo: 'juan@correo.mx',
          dueno_nombre: 'JUAN PEREZ LOPEZ',
          dueno_curp: 'PELJ800101HVZRPN01',
        }),
        porNombre({ id: 4, estado: 'rechazada', motivo: 'La INE no corresponde al dueño', clave: CLAVE, cuenta_nombre: 'Juan Pérez Lara', dueno_nombre: 'JUAN PEREZ LOPEZ' }),
      ],
    }),
  )
}

/** Pone el tema antes de que cargue la app, como lo deja la barra de accesibilidad. */
const conTema = (page: Page, tema: 'claro' | 'oscuro') =>
  page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)

/** WCAG 2.1 A y AA. El lienzo del mapa (MapLibre) es una imagen: su texto alternativo lo da su región. */
async function revisar(page: Page) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).exclude('.maplibregl-canvas').analyze()
  const resumen = r.violations.map((v) => `${v.id}: ${v.help}\n  ${v.nodes.map((n) => n.target.join(' ')).join('\n  ')}`)
  expect(resumen, resumen.join('\n')).toEqual([])
}

for (const tema of ['claro', 'oscuro'] as const) {
  test(`Accesibilidad · Mis predios con el aviso de oposición y la superficie del plano, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularMisPredios(page)
    await page.goto('/mis-predios')
    await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('Cambio de propietario pedido sobre tu predio', { exact: true })).toBeVisible()
    await expect(page.getByText('Cambio de propietario pedido sobre un predio colindante', { exact: true })).toBeVisible()
    await expect(page.getByText('Superficie del plano')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · diálogo «Vincular un predio» con sugerencias y revisión por nombre, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularMisPredios(page)
    await page.goto('/mis-predios')
    await expect(page.getByRole('heading', { name: 'Hidalgo 12', level: 2 })).toBeVisible({ timeout: 15_000 })
    await page.getByText('Agregar predios', { exact: true }).click()
    await page.getByRole('button', { name: 'Vincular predio' }).click()
    const dialogo = page.getByRole('dialog', { name: 'Vincular un predio' })
    await expect(dialogo.getByText('clave que termina en 0008')).toBeVisible()
    await expect(dialogo.getByText(/El Gestor rechazó el predio que termina en 0008/)).toBeVisible()
    await dialogo.getByRole('textbox', { name: 'Folio del último recibo predial' }).fill('TES-2026-0001234')
    await revisar(page)
  })

  test(`Accesibilidad · Personal → Órdenes del Gestor: clasificaciones y vinculaciones por nombre, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularOrdenes(page, gestor)
    await page.goto('/personal/ordenes')
    await expect(page.getByRole('row').filter({ hasText: 'Juan Pérez López' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('row').filter({ hasText: 'Privado → Institución' })).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Personal → Órdenes del Director con las decisiones de clasificación, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularOrdenes(page, director)
    await page.goto('/personal/ordenes')
    const fila = page.getByRole('row').filter({ hasText: 'Privado → Institución' })
    await expect(fila.getByRole('button', { name: 'Aprobar' })).toBeVisible({ timeout: 15_000 })
    await revisar(page)
  })
}
