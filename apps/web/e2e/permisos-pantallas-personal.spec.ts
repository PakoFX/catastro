import { expect, test, type Page } from '@playwright/test'

// #647: una pantalla del personal abierta por URL sin su permiso manda a /error/403 en vez de armarse con un error
// adentro. Los permisos son los de cada rol en la base (AdministracionPruebas.Rf_Rol_01, migraciones 0086 y 0094).
const PERMISOS: Record<string, string[]> = {
  GES: [
    'cedula:editar:todos', 'cobro:proponer:todos', 'documento:revisar:todos', 'documento:subir:todos', 'identidad:validar:todos',
    'movimiento:abrir:exento', 'ot:abrir:todos', 'pago:conciliar:todos', 'pago:proponer:todos', 'pago:referencia:todos',
    'predio:trazar:ot', 'predio:ver:todos', 'recibo:pedir_cancelacion:todos', 'tramite:solicitar:a_nombre', 'tramite:ver:todos',
    'valor:proponer:todos',
  ],
  DIR: [
    'bitacora:leer:todos', 'caso:reasignar:todos', 'cedula:firmar:todos', 'cobro:autorizar:todos', 'controversia:resolver:todos',
    'estadistica:ver:todos', 'movimiento:autorizar:alta', 'movimiento:autorizar:exento', 'movimiento:autorizar:todos',
    'pago:conciliar:todos', 'pago:resolver:todos', 'predio:ver:todos', 'recibo:cancelar:todos', 'tramite:ver:todos',
    'valor:autorizar:todos',
  ],
  ADM: [
    'bitacora:leer:todos', 'caso:reasignar:todos', 'catalogo:administrar:todos', 'predio:ver:todos', 'tramite:ver:todos',
    'trabajo:administrar:todos', 'usuario:administrar:todos', 'webhook:leer:todos',
  ],
  // Un rol del personal creado por el Administrador, sin trámites ni órdenes.
  EST: ['estadistica:ver:todos'],
}

async function sesion(page: Page, rol: string, permisos = PERMISOS[rol]) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol, permisos, elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
}

const SIN_PERMISO: [rol: string, rutas: string[]][] = [
  ['GES', [
    '/personal/estadisticas', '/personal/bitacora', '/personal/catalogos', '/personal/roles', '/personal/tarifas',
    '/personal/trabajos', '/personal/usuarios', '/personal/usuarios/7', '/personal/webhooks',
  ]],
  ['ADM', ['/personal/valores', '/personal/estadisticas', '/personal/identidades']],
  ['DIR', ['/personal/identidades', '/personal/usuarios', '/personal/catalogos']],
  ['EST', ['/personal/bandeja', '/personal/bandeja/CAT-2026-000001', '/personal/ordenes', '/personal/ordenes/3']],
]

for (const [rol, rutas] of SIN_PERMISO) {
  for (const ruta of rutas) {
    test(`#647 · ${rol} sin permiso en ${ruta} termina en /error/403`, async ({ page }) => {
      await sesion(page, rol)
      await page.goto(ruta)
      await expect(page).toHaveURL((u) => u.pathname === '/error/403')
    })
  }
}

// Con el permiso, la pantalla se abre: la guardia no deja fuera a quien la API sí atiende.
const CON_PERMISO: [rol: string, ruta: string, titulo: string][] = [
  ['GES', '/personal/identidades', 'Identidades por validar'],
  ['GES', '/personal/valores', 'Zonas y valores'],
  ['DIR', '/personal/valores', 'Zonas y valores'],
  ['DIR', '/personal/estadisticas', 'Servicios por colonia'],
  ['ADM', '/personal/usuarios', 'Usuarios'],
  ['ADM', '/personal/roles', 'Roles y permisos'],
  ['ADM', '/personal/webhooks', 'Webhooks de Openpay'],
]

// La lista de órdenes también es donde se abren y autorizan las altas exentas y se deciden las vinculaciones por nombre.
for (const permiso of ['movimiento:abrir:exento', 'movimiento:autorizar:exento', 'identidad:validar:todos']) {
  test(`#647 · solo con ${permiso} se abre la lista de órdenes`, async ({ page }) => {
    await sesion(page, 'GES', [permiso])
    await page.goto('/personal/ordenes')
    await expect(page.getByRole('heading', { name: 'Órdenes de trabajo', exact: true })).toBeVisible()
    expect(new URL(page.url()).pathname).toBe('/personal/ordenes')
  })
}

for (const [rol, ruta, titulo] of CON_PERMISO) {
  test(`#647 · ${rol} con permiso abre ${ruta}`, async ({ page }) => {
    await sesion(page, rol)
    await page.goto(ruta)
    await expect(page.getByRole('heading', { name: titulo, exact: true })).toBeVisible()
    expect(new URL(page.url()).pathname).toBe(ruta)
  })
}
