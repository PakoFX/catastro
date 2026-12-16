import { expect, test, type Page } from '@playwright/test'

const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070a'
const FOLIO = 'CAT-2026-000604'

async function sesion(page: Page, rol: string, permisos: string[]) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol, permisos, elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
}

async function predios(page: Page) {
  const predio = {
    uuid: UUID, clave: '0104000010100100700001', colonia: 'Centro', calle_frente: 'Hidalgo', numero_postal: '12',
    estado: 'activo', superficie_m2: '100.00', al_corriente: true, propio: true,
  }
  await page.route('**/api/v1/predios/mios', (r) => r.fulfill({ json: [predio] }))
  await page.route('**/api/v1/predios/mios/geometria', (r) => r.fulfill({ json: { type: 'FeatureCollection', features: [] } }))
  await page.route('**/api/v1/predios/mios/oposiciones', (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/predios/${UUID}`, (r) => r.fulfill({ json: { ...predio, titular: 'Demo' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
}

test('#604 · Ciudadano con permiso de consulta conserva recibos y ficha', async ({ page }) => {
  await sesion(page, 'CIU', ['predio:ver:propios'])
  await predios(page)
  await page.goto('/mis-predios')
  const menu = page.getByRole('navigation', { name: 'Principal' })
  await expect(menu.getByRole('link')).toHaveText(['Inicio', 'Verificar documento', 'Mis predios', 'Pagos del predial', 'Mi identidad'])
  await expect(page.getByRole('tab', { name: 'Ficha' })).toBeEnabled()
  await expect(page.getByRole('tab', { name: 'Seguimiento' })).toHaveCount(0)
  await page.getByRole('link', { name: 'Trámites del predio' }).click()
  // #1136: «Pagos del predial» también está en el menú y en el pie; aquí importa el botón del predio.
  await expect(page.getByRole('main').getByRole('link', { name: 'Pagos del predial', exact: true })).toHaveAttribute('href', `/recibos?predio=${UUID}`)
  await expect(page.getByRole('button', { name: 'Solicitar cédula catastral' })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Movimientos del predio' })).toHaveCount(0)
  await expect(page.getByText('Agregar predios', { exact: true })).toHaveCount(0)

  await page.goto('/servicios/cedula')
  await expect(page.getByRole('heading', { name: 'Cédula catastral', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Solicitar trámite' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Consultar mi predio' })).toBeVisible()
})

test('#604 · Persona moral con instrumento puede solicitar documentos y consultar su expediente', async ({ page }) => {
  await sesion(page, 'MOR', ['predio:ver:instrumento', 'tramite:solicitar:instrumento'])
  await predios(page)
  const expediente = `/mis-tramites/${FOLIO}`
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: {
    folio: FOLIO, tipo: 'cedula', estado: 'recibido', fecha_solicitud: '2026-12-09T10:00:00Z', fecha_limite: '2027-01-12',
    titular: 'Demo MOR', eventos: [], requisitos: [{ clave: 'INE', nombre: 'Identificación oficial', obligatorio: true }],
  } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: {
    mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [],
  } }))

  await page.goto('/mis-predios?vista=tramites')
  await expect(page.getByRole('button', { name: 'Solicitar cédula catastral' })).toBeEnabled()
  await expect(page.getByRole('button', { name: 'Constancia de no adeudo' })).toBeEnabled()
  await expect(page.getByRole('heading', { name: 'Movimientos del predio' })).toHaveCount(0)
  await expect(page.getByRole('tab', { name: 'Seguimiento' })).toHaveCount(0)

  await page.goto(expediente)
  await expect(page.getByText('Identificación oficial', { exact: true })).toBeVisible()
  await expect(page.locator('input[type=file]')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Enviar a revisión' })).toHaveCount(0)
  await page.goto(`${expediente}/pago`)
  await expect(page.getByRole('heading', { name: 'No tienes permiso para ver esta sección' })).toBeVisible()
})

const menus = [
  {
    rol: 'GES', permisos: ['tramite:ver:todos', 'documento:revisar:todos', 'predio:trazar:ot', 'pago:conciliar:todos'],
    enlaces: ['Inicio', 'Bandeja de trámites', 'Revisión de documentos', 'Editor cartográfico', 'Consultas de ciudadanos', 'Pagos y conciliación'],
  },
  {
    rol: 'DIR', permisos: ['tramite:ver:todos', 'cedula:firmar:todos', 'movimiento:autorizar:todos'],
    enlaces: ['Inicio', 'Bandeja de trámites', 'Firma de cédulas', 'Autorización de trazos', 'Consultas de ciudadanos'],
  },
  {
    rol: 'ADM', permisos: ['usuario:administrar:todos', 'tramite:ver:todos', 'caso:reasignar:todos', 'predio:ver:todos'],
    enlaces: ['Inicio', 'Visor cartográfico', 'Bandeja de trámites', 'Órdenes de trabajo', 'Consultas de ciudadanos', 'Usuarios y roles'],
  },
]

test('#816 · el Administrador llega a «Órdenes de trabajo» desde el menú y la lista no le ofrece acciones', async ({ page }) => {
  await sesion(page, 'ADM', menus[2].permisos)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))
  await page.route('**/api/v1/ordenes-trabajo**', (r) => r.fulfill({ json: [] }))
  await page.goto('/personal')
  const menu = page.getByRole('navigation', { name: 'Secciones' })
  await menu.getByRole('link', { name: 'Órdenes de trabajo' }).click()
  await expect(page).toHaveURL(/\/personal\/ordenes$/)
  await expect(page.getByRole('heading', { name: 'Órdenes de trabajo', level: 1 })).toBeVisible()
  await expect(menu.getByRole('link', { name: 'Órdenes de trabajo' })).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('main').getByRole('button', { name: /Cambiar clasificación|Bien municipal/ })).toHaveCount(0)
})

for (const { rol, permisos, enlaces } of menus) {
  test(`#604 · ${rol} solo ve accesos habilitados por sus permisos`, async ({ page }) => {
    await sesion(page, rol, permisos)
    await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
    await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.route('https://api.open-meteo.com/v1/forecast?**', (r) => r.fulfill({ status: 503 }))
    await page.goto('/personal')
    const menu = page.getByRole('navigation', { name: 'Secciones' })
    await expect(menu.getByRole('link')).toHaveText(enlaces)
    await expect(menu.getByRole('listitem')).toHaveCount(enlaces.length)
    await expect(menu.locator('[aria-disabled], [disabled]')).toHaveCount(0)
    if (rol === 'ADM') {
      await page.goto('/servicios/recibos')
      await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Ir al backoffice' })).toBeVisible()
      await expect(page.getByRole('link', { name: /Consultar mi predio|Consultar recibos/ })).toHaveCount(0)
    }
  })
}

test('#604 · Conciliación distingue permiso de propuesta y propuesta pendiente', async ({ page }) => {
  const permisos = ['pago:conciliar:todos']
  await sesion(page, 'GES', permisos)
  await page.route('**/api/v1/pagos/conciliacion', (r) => r.fulfill({ json: {
    discrepancias: [{ pago_id: 604, folio: FOLIO, openpay_id: 'cargo604', metodo: 'store', monto: '200.00', monto_orden: '150.00', motivo: 'Importe distinto', requiere_confirmar_devolucion: false }],
    cancelaciones: [], cargos_abiertos: 0, siguiente: null,
  } }))

  await page.goto('/personal/conciliacion')
  await expect(page.getByText(FOLIO, { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Conciliar ahora' })).toBeEnabled()
  await expect(page.getByRole('button', { name: 'Proponer solución' })).toHaveCount(0)
  await expect(page.getByRole('columnheader', { name: 'Acciones' })).toHaveCount(0)

  await sesion(page, 'GES', [...permisos, 'pago:proponer:todos'])
  await page.reload()
  await expect(page.getByRole('button', { name: 'Proponer solución' })).toBeEnabled()

  await sesion(page, 'DIR', [...permisos, 'pago:resolver:todos'])
  await page.reload()
  await expect(page.getByRole('button', { name: 'Aceptar', exact: true })).toBeDisabled()
  await expect(page.getByText('En espera de la propuesta del Gestor.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Proponer solución' })).toHaveCount(0)
})

test('#604 · Administrador edita solo permisos asignables y conserva el obligatorio', async ({ page }) => {
  const fijo = { permiso: 'usuario:administrar:todos', descripcion: 'Usuarios y roles', no_lo_reciben: ['GES', 'DIR'] }
  const permitido = { permiso: 'predio:ver:todos', descripcion: 'Consultar predios', no_lo_reciben: [] }
  const prohibido = { permiso: 'cedula:firmar:todos', descripcion: 'Firmar cédulas', no_lo_reciben: ['GES', 'ADM'] }
  await sesion(page, 'ADM', [fijo.permiso])
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { total: 1, elementos: [
    { clave: 'ADM', nombre: 'Administrador', sistema: true, base: 'ADM', usuarios: 1, permisos: [fijo] },
  ] } }))
  await page.route('**/api/v1/permisos', (r) => r.fulfill({ json: { total: 3, elementos: [fijo, permitido, prohibido] } }))
  let enviados: unknown
  await page.route('**/api/v1/roles/ADM/permisos', (r) => {
    enviados = r.request().postDataJSON()
    return r.fulfill({ status: 204 })
  })

  await page.goto('/personal/roles')
  await page.getByRole('button', { name: 'Editar permisos' }).click()
  const dialogo = page.getByRole('dialog')
  const opcion = dialogo.getByRole('checkbox', { name: /Consultar predios/ })
  await expect(dialogo.getByRole('checkbox')).toHaveCount(1)
  await expect(opcion).toBeEnabled()
  await opcion.check()
  await dialogo.getByRole('button', { name: 'Guardar permisos' }).click()
  await expect(dialogo).toHaveCount(0)
  expect(enviados).toEqual({ permisos: [fijo.permiso, permitido.permiso] })
})

test('#815 · un rol con base Gestor no ofrece los permisos que la API rechaza', async ({ page }) => {
  const p = (permiso: string, no_lo_reciben: string[] = []) => ({ permiso, descripcion: permiso, no_lo_reciben })
  const ver = p('predio:ver:todos')
  await sesion(page, 'ADM', ['usuario:administrar:todos'])
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { total: 1, elementos: [
    { clave: 'AUX', nombre: 'Auxiliar', sistema: false, base: 'GES', usuarios: 0, permisos: [ver] },
  ] } }))
  await page.route('**/api/v1/permisos', (r) => r.fulfill({ json: { total: 4, elementos: [
    ver, p('valor:autorizar:todos', ['GES', 'ADM']), p('pago:pagar:propios', ['GES', 'DIR', 'ADM']), p('valor:proponer:todos', ['DIR', 'ADM']),
  ] } }))
  await page.goto('/personal/roles')
  await page.getByRole('button', { name: 'Editar permisos' }).click()
  const casillas = page.getByRole('dialog').getByRole('checkbox')
  await expect(casillas).toHaveCount(2)
  await expect(page.getByRole('dialog').getByText('valor:proponer:todos').first()).toBeVisible()
  await expect(page.getByRole('dialog').getByText('pago:pagar:propios')).toHaveCount(0)
})
