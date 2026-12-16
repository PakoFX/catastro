import { expect, test, type Page } from '@playwright/test'

// MIG-12 (#311): en la visita del alta el Gestor ve lo que declaró el ciudadano y captura uso y construcciones. API simulada.
const FOLIO = 'CAT-2026-000777'

const tramite = (estado: string) => ({
  folio: FOLIO,
  tipo: 'alta',
  estado,
  fecha_solicitud: '2026-12-01T09:00:00Z',
  fecha_limite: '2026-12-22',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  eventos: [],
  requisitos: [],
})

const caso = { asignado: null, mio: false, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null, causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] }

const captura = (editable: boolean) => ({
  capturada: false,
  editable,
  enviable: false,
  tipo_predio: 'urbano',
  datos: { uso: 'habitacional', estado_fisico: 'construido', tipo_suelo: null, coeficientes: [], construcciones: [] },
  avaluo: { terreno: '0.00', construcciones: '0.00', total: '0.00', provisional: true },
  coeficientes: [],
  tipologias: [{ id: 2, nombre: 'Habitacional medio', valor_m2: '6800.00' }],
  conservaciones: [{ clave: 'regular', nombre: 'Regular' }],
  terminaciones: [{ clave: 'terminada', nombre: 'Terminada' }],
  declarado: 'casa_2',
})

const cobros = {
  listo: true,
  tarifas: [{ tarifa_id: 3, concepto: 'Plano catastral (hasta 1,000 m²)', monto: '500.00', por_unidad: false }],
  propuesta: null,
  sugerencia: { superficie_declarada_m2: '120.00', renglones: [{ tarifa_id: 3, cantidad: 1, importe: '500.00' }], total: '500.00' },
}

async function abrir(page: Page, estado: string, editable: boolean, extra: string[] = [], deCaso = caso) {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'cedula:editar:todos', ...extra] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/cobros`, (r) => r.fulfill({ json: cobros }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite(estado) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: deCaso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: captura(editable) }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
}

test('MIG-12 · en el alta el Gestor ve lo declarado y captura uso y construcciones', async ({ page }) => {
  await abrir(page, 'por_autorizar', true)
  await expect(page.getByText('Uso y construcciones del predio', { exact: true })).toBeVisible()
  await expect(page.getByText('El ciudadano declaró: Casa de 2 pisos.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Guardar captura' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enviar a firma' })).toHaveCount(0)
})

test('MIG-12 · con el plano en manos del Director, la captura del alta es de solo lectura', async ({ page }) => {
  await abrir(page, 'por_autorizar', false)
  await expect(page.getByRole('status').filter({ hasText: 'Plano con el Director: solo lectura' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Guardar captura' })).toHaveCount(0)
})

test('MIG-12 · la captura y los cobros del alta no se duplican al refrescar la página', async ({ page }) => {
  const claves: string[] = []
  page.on('console', (m) => {
    if (m.text().includes('same key')) claves.push(m.text())
  })
  await abrir(page, 'por_autorizar', true, ['cobro:proponer:todos'])
  await expect(page.getByRole('heading', { name: 'Cobros', exact: true })).toBeVisible()
  // Al volver a la ventana, React Query refresca el trámite: con claves repetidas, React duplicaba los paneles.
  await page.evaluate(() => window.dispatchEvent(new Event('focus')))
  await page.waitForTimeout(500)
  await expect(page.getByText('Uso y construcciones del predio', { exact: true })).toHaveCount(1)
  await expect(page.getByRole('heading', { name: 'Cobros', exact: true })).toHaveCount(1)
  expect(claves).toEqual([])
})

test('MIG-20 · si el caso lo lleva otro Gestor, la captura es de solo lectura y dice quién la lleva', async ({ page }) => {
  await abrir(page, 'por_autorizar', false, [], { ...caso, asignado: 'DEMO GES', mio: false })
  await expect(page.getByRole('status').filter({ hasText: 'Lo lleva otro Gestor: solo lectura' })).toContainText('La captura la edita DEMO GES')
  await expect(page.getByRole('button', { name: 'Guardar captura' })).toHaveCount(0)
})
