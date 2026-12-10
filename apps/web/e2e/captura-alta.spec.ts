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

async function abrir(page: Page, estado: string, editable: boolean) {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'cedula:editar:todos'] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite(estado) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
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
