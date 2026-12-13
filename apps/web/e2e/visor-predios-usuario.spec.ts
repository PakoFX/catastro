import { expect, test, type Page } from '@playwright/test'

// #915: en el visor, el Administrador elige un usuario, ve sus predios y, de cada uno, lo que pidió: los casos
// abiertos arriba, la línea de tiempo (solicitud, se le pidió pagar, pagó) y el total pagado. API simulada.

const ADM = {
  rol: 'ADM',
  elevada: true,
  segundo_factor: true,
  tiene_efirma: false,
  permisos: ['predio:ver:todos', 'usuario:administrar:todos'],
}
const PREDIO = '01900000-0000-7000-8000-000000000915'
const fila = { id: 7, correo: 'ana@demo.catastro.example', nombre: 'Ana López', estado: 'activo', creado_en: '2026-11-01T15:00:00Z', rol: { clave: 'CIU', nombre: 'Ciudadano' }, tiene_totp: false, tiene_efirma: false, ultimo_acceso: null }

async function preparar(page: Page, predios: unknown[]) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ADM }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/usuarios?**', (r) => r.fulfill({ json: { elementos: [fila], total: 1 } }))
  await page.route('**/api/v1/usuarios/7', (r) => r.fulfill({ status: 404, json: { title: 'No encontrado', status: 404 } }))
  await page.route('**/api/v1/usuarios/7/predios', (r) =>
    r.fulfill({ json: { predios, caja: predios.length ? [-94.46, 18.13, -94.45, 18.14] : null } }),
  )
  await page.route(`**/api/v1/usuarios/7/predios/${PREDIO}/tramites`, (r) =>
    r.fulfill({
      json: {
        total_pagado: '250.00',
        tramites: [
          {
            folio: 'CAT-2026-000102', tipo: 'no_adeudo', estado: 'en_revision', abierto: true, fecha_solicitud: '2026-12-08T16:00:00Z',
            fecha_limite: '2026-12-18', dias_habiles: 4, gestor: 'Gestor Demo', total_pagado: '0.00', documentos: [],
            linea: [{ cuando: '2026-12-08T16:00:00Z', tipo: 'solicitud', estado: 'recibido', detalle: null, monto: null, medio: null, folio: null, codigo: null }],
          },
          {
            folio: 'CAT-2026-000101', tipo: 'cedula', estado: 'emitido', abierto: false, fecha_solicitud: '2026-12-01T16:00:00Z',
            fecha_limite: null, dias_habiles: null, gestor: 'Gestor Demo', total_pagado: '250.00',
            documentos: [{ nombre: 'Escritura', estado: 'aprobado_manual', motivo: null, subido_en: '2026-12-01T16:05:00Z' }],
            linea: [
              { cuando: '2026-12-01T16:00:00Z', tipo: 'solicitud', estado: 'recibido', detalle: null, monto: null, medio: null, folio: null, codigo: null },
              { cuando: '2026-12-02T16:00:00Z', tipo: 'orden', estado: 'pagada', detalle: 'Cédula catastral', monto: '250.00', medio: null, folio: null, codigo: null },
              { cuando: '2026-12-02T17:00:00Z', tipo: 'pago', estado: 'completed', detalle: null, monto: '250.00', medio: 'tarjeta', folio: 'R-2026-000010', codigo: null },
              { cuando: '2026-12-03T17:00:00Z', tipo: 'documento', estado: 'vigente', detalle: 'cedula', monto: null, medio: null, folio: 'CED-2026-000005', codigo: PREDIO },
            ],
          },
        ],
      },
    }),
  )
  // La ficha y el historial no son de este ticket: se responde vacío.
  await page.route(`**/api/v1/predios/${PREDIO}**`, (r) => r.fulfill({ status: 404, json: { title: 'No encontrado', status: 404 } }))
}

test('#915 · el Administrador elige un usuario, ve sus predios y lo que pidió de cada uno', async ({ page }) => {
  await preparar(page, [
    { uuid: PREDIO, clave: '30-001-001-001-001', colonia: 'Centro', calle: 'Hidalgo', numero: '12', relacion: 'titular', porcentaje: '100.00', medio: null, vinculado_en: null },
  ])
  await page.goto('/personal/visor-catastral')
  // Como en la bitácora: se escriben 3 letras, aparece la opción y se elige el correo.
  await page.getByLabel('Usuario').fill('ana')
  await expect(page.locator('datalist option[value="ana@demo.catastro.example"]')).toBeAttached()
  await page.getByLabel('Usuario').fill('ana@demo.catastro.example')
  await expect(page).toHaveURL(/usuario=7/)
  const lista = page.getByRole('list', { name: 'Predios del usuario' })
  await expect(lista.getByRole('button', { name: /Centro/ })).toBeVisible()
  await expect(lista.getByText('Titular')).toBeVisible()

  await lista.getByRole('button', { name: /Centro/ }).click()
  await expect(page.getByRole('heading', { name: 'Lo que pidió de este predio' })).toBeVisible()
  await expect(page.getByText('Total pagado:')).toContainText('250.00')
  await expect(page.getByRole('heading', { name: 'Casos abiertos (1)' })).toBeVisible()
  await expect(page.getByText('Lo lleva Gestor Demo · le quedan 4 días hábiles')).toBeVisible()
  const linea = page.getByRole('list', { name: 'Línea de tiempo de CAT-2026-000101' })
  await expect(linea.getByText(/Se le pidió pagar .*250\.00/)).toBeVisible()
  await expect(linea.getByText(/Pagó .*250\.00 con tarjeta · recibo R-2026-000010/)).toBeVisible()
  await expect(linea.getByText('Se le entregó Cédula catastral con folio CED-2026-000005')).toBeVisible()

  await page.getByRole('button', { name: 'Cambiar usuario' }).click()
  await expect(page).not.toHaveURL(/usuario=/)
  await expect(page.getByLabel('Usuario')).toBeVisible()
})

test('#915 · un usuario sin predios lo dice', async ({ page }) => {
  await preparar(page, [])
  await page.goto('/personal/visor-catastral?usuario=7')
  await expect(page.getByText('Este usuario no tiene predios registrados.')).toBeVisible()
})

test('#915 · el Gestor no ve la lista de usuarios en el visor', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...ADM, rol: 'GES', permisos: ['predio:ver:todos'] } }))
  await page.route('**/api/v1/tiles/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.goto('/personal/visor-catastral?usuario=7')
  await expect(page.getByRole('heading', { name: 'Visor cartográfico' })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByLabel('Usuario')).toHaveCount(0)
  await expect(page.getByText(/Predios de/)).toHaveCount(0)
})
