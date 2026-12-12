import { expect, test, type Locator, type Page } from '@playwright/test'

// #695: en Conciliación y en Zonas y valores, la tabla escondía el estado y los botones del Director a 390 px, y la
// conciliación también a 1280 px. API simulada (page.route), sin base.

const director = (permisos: string[]) => ({ rol: 'DIR', nombre: 'Demo DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos })
const gestor = (permisos: string[]) => ({ rol: 'GES', nombre: 'Demo GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos })

const discrepancia = {
  pago_id: 31,
  folio: 'CAT-2026-000123',
  openpay_id: 'trzjaozcik8msyqshka4',
  metodo: 'bank_account',
  monto: '969.98',
  monto_orden: '1293.31',
  completado_en: '2026-11-20T10:00:00Z',
  motivo: 'Openpay cobró un monto distinto al de la orden de pago: el ciudadano pagó de menos por SPEI y el trámite sigue sin avanzar.',
  propuesta: 'Pedir al ciudadano la diferencia con una orden nueva y dejar el trámite en espera hasta que se confirme.',
  requiere_confirmar_devolucion: false,
}
const reporte = (propuesta: string | null) => ({
  discrepancias: [{ ...discrepancia, propuesta }],
  cancelaciones: [],
  cargos_abiertos: 2,
  siguiente: '2026-12-11T09:00:00Z',
})

const propuesta = {
  id: 9,
  tipo: 'suelo',
  descripcion: 'Valor de suelo de la colonia Puerto México: de $1,250.00 a $1,480.00 por m²',
  motivo: 'Actualización del estudio de mercado de 2026 para las calles con pavimento y drenaje nuevos.',
  desde: '2027-01-01',
  afectados: 1234,
  estado: 'por_autorizar',
  motivo_decision: null,
  mia: false,
  propuesta_en: '2026-12-01T10:00:00Z',
  poligono: null,
  lote: null,
  region_id: null,
}

async function simular(page: Page, sesion: object) {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({ json: [propuesta] }))
  await page.route('**/api/v1/valores/catalogo', (r) => r.fulfill({ json: { colonias: [], tipologias: [], regiones: [], servicios: [] } }))
}

/** El botón se ve completo dentro de la ventana, sin desplazar la tabla de lado. */
async function seVeSinDesplazar(page: Page, boton: Locator) {
  await expect(boton).toBeVisible()
  const ancho = page.viewportSize()!.width
  const caja = (await boton.boundingBox())!
  expect(caja.x).toBeGreaterThanOrEqual(0)
  expect(caja.x + caja.width).toBeLessThanOrEqual(ancho)
}

async function sinScrollDeLado(tabla: Locator) {
  const contenedor = tabla.locator('xpath=ancestor::*[@data-slot="table-container"][1]')
  expect(await contenedor.evaluate((n) => n.scrollWidth - n.clientWidth)).toBeLessThanOrEqual(1)
}

for (const ancho of [390, 1280]) {
  test(`#695 · a ${ancho} px el Director ve el motivo, Aceptar y Devolver de la conciliación sin desplazar`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simular(page, director(['pago:conciliar:todos', 'pago:resolver:todos']))
    await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: reporte(discrepancia.propuesta) }))
    await page.goto('/personal/conciliacion')
    const tabla = page.getByRole('table', { name: 'Cobros por conciliar' })
    await expect(tabla.getByText(discrepancia.motivo)).toBeVisible()
    await sinScrollDeLado(tabla)
    await seVeSinDesplazar(page, tabla.getByRole('button', { name: 'Aceptar' }))
    await seVeSinDesplazar(page, tabla.getByRole('button', { name: 'Devolver' }))
  })

  test(`#695 · a ${ancho} px «Proponer solución» del Gestor no se encima sobre el motivo`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simular(page, gestor(['pago:conciliar:todos', 'pago:proponer:todos']))
    await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: reporte(null) }))
    await page.goto('/personal/conciliacion')
    const tabla = page.getByRole('table', { name: 'Cobros por conciliar' })
    const motivo = tabla.getByRole('cell').filter({ hasText: discrepancia.motivo })
    const boton = tabla.getByRole('button', { name: 'Proponer solución' })
    await seVeSinDesplazar(page, boton)
    const a = (await motivo.boundingBox())!
    const b = (await boton.boundingBox())!
    const seEncima = a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height
    expect(seEncima).toBe(false)
  })

  test(`#695 · a ${ancho} px el Director ve el estado y los tres botones de Zonas y valores sin desplazar`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await simular(page, director(['valor:autorizar:todos']))
    await page.goto('/personal/valores')
    const tabla = page.getByRole('table', { name: 'Propuestas de valores' })
    await expect(tabla.getByText('Por autorizar')).toBeVisible()
    await sinScrollDeLado(tabla)
    for (const nombre of ['Aprobar', 'Devolver', 'Rechazar']) await seVeSinDesplazar(page, tabla.getByRole('button', { name: nombre }))
  })
}

test('#695 · en teléfono la conciliación sin pendientes dice el mensaje completo', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'Solo en teléfono')
  await simular(page, director(['pago:conciliar:todos', 'pago:resolver:todos']))
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: { discrepancias: [], cancelaciones: [], cargos_abiertos: 0, siguiente: null } }))
  await page.goto('/personal/conciliacion')
  const mensaje = page.getByText('Todo cuadra: no hay cobros por resolver.')
  await seVeSinDesplazar(page, mensaje)
})
