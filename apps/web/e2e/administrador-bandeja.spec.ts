import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

const FOLIO = 'CAT-2026-000906'
const PERMISOS = ['usuario:administrar:todos', 'bitacora:leer:todos', 'tramite:ver:todos', 'caso:reasignar:todos']
const MOTIVO = 'Nadie lo tomó en la mañana'

test('RF-CAS-06 · el Administrador encuentra y asigna un caso libre con motivo (#456)', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: PERMISOS } }),
  )
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))

  let asignado: string | null = null
  const tramite = {
    folio: FOLIO, tipo: 'cedula', estado: 'en_revision', fecha_solicitud: '2026-12-09T09:00:00Z',
    fecha_limite: '2026-12-31', titular: 'DEMO CIU', clave: null, dias_habiles: 10,
  }
  const caso = () => ({
    asignado, mio: false, falta_aceptar: false, visitas: [], tipos_documento: [],
    movimientos: asignado ? [{ tipo: 'reasignar', de: null, a: asignado, por: 'María Flores', motivo: MOTIVO, creado_en: '2026-12-10T15:30:00Z' }] : [],
  })
  await page.route('**/api/v1/casos/gestores**', (r) => {
    const delCaso = new URL(r.request().url()).searchParams.has('folio')
    return r.fulfill({ json: delCaso && asignado ? [] : [{ id: 7, nombre: 'Rosa Relevo', abiertos: asignado ? 3 : 2 }] })
  })
  await page.route('**/api/v1/tramites?*', (r) => {
    const libres = new URL(r.request().url()).searchParams.get('caso') === 'libres'
    const elementos = libres && asignado ? [] : [{ ...tramite, asignado }]
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({ json: { ...tramite, asignado, gestor: asignado, direccion: 'Calle Prueba 12', eventos: [], requisitos: [] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso() }))
  let cuerpo: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso/reasignar`, (r) => {
    cuerpo = r.request().postDataJSON()
    asignado = 'Rosa Relevo'
    return r.fulfill({ json: caso() })
  })

  await page.goto('/personal')
  await expect(page.getByRole('navigation', { name: 'Secciones' }).getByRole('link', { name: 'Bandeja de trámites' })).toBeVisible()
  await page.getByRole('link', { name: 'Ver casos sin asignar' }).click()
  await expect(page).toHaveURL(/\/personal\/bandeja\?caso=libres/)
  await expect(page.getByRole('navigation', { name: 'Casos' }).getByRole('link', { name: 'Libres' })).toHaveAttribute('aria-current', 'page')
  await page.getByLabel('Gestor', { exact: true }).click()
  await expect(page.getByRole('option', { name: 'Rosa Relevo · 2 casos abiertos' })).toBeVisible()
  await page.keyboard.press('Escape')
  await page.getByRole('link', { name: FOLIO }).click()
  await expect(page).toHaveURL(new RegExp(`/personal/bandeja/${FOLIO}`))

  const selector = page.getByLabel('Gestor que lo recibe')
  const asignar = page.getByRole('button', { name: 'Asignar', exact: true })
  await expect(page.getByRole('heading', { name: 'Asignar caso' })).toBeVisible()
  await expect(asignar).toBeDisabled()
  await sinBrincos(page, { selector, asignar }, async () => {
    await selector.click()
    await page.getByRole('option', { name: 'Rosa Relevo · 2 casos abiertos' }).click()
    await expect(asignar).toBeEnabled()
  })
  await asignar.click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo.getByRole('heading', { name: `Asignar ${FOLIO}` })).toBeVisible()
  await dialogo.getByLabel('Motivo').fill(MOTIVO)
  await dialogo.getByRole('button', { name: 'Asignar', exact: true }).click()
  await expect(dialogo).toBeHidden()
  expect(cuerpo).toEqual({ gestor: 7, motivo: MOTIVO })
  await expect(page.getByText(`${FOLIO} asignado a Rosa Relevo`, { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Reasignar caso' })).toBeVisible()
  await expect(page.getByText('María Flores se lo asignó a Rosa Relevo.')).toBeVisible()
  await expect(page.getByText(`Motivo: ${MOTIVO}`)).toBeVisible()

  // No firma, no captura y no trabaja el caso: eso es del Director y del Gestor.
  await expect(page.getByRole('button', { name: /Firmar/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Tomar el caso|Tomar caso/ })).toHaveCount(0)
  await expect(page.getByText('Captura de la cédula')).toHaveCount(0)

  await page.goBack()
  await expect(page.getByText('No hay trámites con estos filtros.')).toBeVisible()
  await page.getByLabel('Gestor', { exact: true }).click()
  await expect(page.getByRole('option', { name: 'Rosa Relevo · 3 casos abiertos' })).toBeVisible()
})

test('#826 · la pestaña «Cobros por autorizar» es solo de quien los autoriza', async ({ page }) => {
  for (const [rol, permisos, ve] of [['DIR', ['tramite:ver:todos', 'cobro:autorizar:todos'], 1], ['GES', ['tramite:ver:todos', 'documento:revisar:todos'], 0]] as const) {
    await page.unrouteAll({ behavior: 'ignoreErrors' })
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos } }))
    await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.goto('/personal/bandeja')
    await expect(page.getByRole('navigation', { name: 'Casos' }).getByRole('link', { name: 'Todos' })).toBeVisible()
    await expect(page.getByRole('navigation', { name: 'Casos' }).getByRole('link', { name: 'Cobros por autorizar' })).toHaveCount(ve)
  }
})

for (const ancho of [1024, 1366, 1920]) {
  test(`#985 · a ${ancho} px los filtros «Gestor» y «Ordenar por» del Director no se enciman`, async ({ page }) => {
    await page.setViewportSize({ width: ancho, height: 900 })
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
      rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'caso:reasignar:todos'],
    } }))
    await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [{ id: 4, nombre: 'Demo Gestor de Pruebas con Nombre Largo', abiertos: 15 }] }))
    await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.goto('/personal/bandeja?gestor=4&orden=recientes')
    const gestor = page.locator('#gestor')
    const orden = page.locator('#orden')
    await expect(gestor).toContainText('Demo Gestor')
    const a = (await gestor.boundingBox())!
    const b = (await orden.boundingBox())!
    // O van en renglones distintos, o el Gestor termina antes de que empiece «Ordenar por».
    expect(a.y + a.height <= b.y || a.x + a.width <= b.x).toBe(true)
    // El texto no se sale de su caja.
    const valor = gestor.locator('[data-slot=select-value]')
    expect(await valor.evaluate((e) => e.getBoundingClientRect().right <= e.parentElement!.getBoundingClientRect().right + 0.5)).toBe(true)
  })
}
