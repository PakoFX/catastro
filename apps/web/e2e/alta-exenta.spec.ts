import { expect, test, type Page } from '@playwright/test'

// #692 (RF-MOV-10): el detalle del alta de un bien municipal, ejido o institución, como la ve quien la abrió. API simulada.
const FOLIO = 'CAT-2026-000692'
const gestor = {
  rol: 'GES',
  elevada: true,
  segundo_factor: true,
  tiene_efirma: false,
  permisos: ['tramite:ver:todos', 'documento:revisar:todos', 'movimiento:abrir:exento', 'cedula:editar:todos', 'cobro:proponer:todos'],
}
const tramite = (estado: string, cancelacion: object) => ({
  folio: FOLIO,
  tipo: 'alta',
  estado,
  fecha_solicitud: '2026-12-10T09:00:00Z',
  fecha_limite: '2027-01-04',
  titular: 'Ejido de prueba',
  clave: null,
  direccion: '',
  eventos: [{ de: null, a: 'recibido', creado_en: '2026-12-10T09:00:00Z', motivo: null, quien: 'Solicitante' }],
  requisitos: [{ clave: 'DOCUMENTO_EXENTO', nombre: 'Documento que acredita el bien', obligatorio: true, condicion: null, documento: null }],
  cancelacion,
  de_oficio: true,
})
const caso = { asignado: null, mio: false, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null, causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] }
const captura = {
  capturada: false, editable: true, enviable: false, tipo_predio: 'urbano',
  datos: { uso: 'indefinido', tipo_suelo: null, estado_fisico: null, coeficientes: [], construcciones: [] },
  avaluo: { terreno: '0.00', construcciones: '0.00', total: '0.00', provisional: true },
  coeficientes: [], tipologias: [], conservaciones: [], terminaciones: [], declarado: null,
}

async function abrir(page: Page, detalle: object) {
  const cobros: string[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: captura }))
  await page.route(`**/api/v1/tramites/${FOLIO}/cobros`, (r) => (cobros.push(r.request().url()), r.fulfill({ status: 404 })))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Alta de predio' })).toBeVisible({ timeout: 15_000 })
  return cobros
}

test('#692 · sin cobros ni declaración del ciudadano, y quien la abrió la puede cancelar', async ({ page }) => {
  const cobros = await abrir(page, tramite('pagado', { puede: true, hasta: null, motivo: null }))
  let cancelado = false
  await page.route(`**/api/v1/tramites/${FOLIO}/cancelar`, (r) => {
    cancelado = true
    return r.fulfill({ json: tramite('cancelado', { puede: false, hasta: null, motivo: null }) })
  })
  await expect(page.getByText('Lo abriste tú.')).toBeVisible()
  await expect(page.getByText('Uso y construcciones del predio')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Cobros' })).toHaveCount(0)
  await expect(page.getByText(/El ciudadano declaró/)).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Tomar caso' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Programar visita' })).toHaveCount(0)
  expect(cobros).toEqual([])

  await page.getByRole('button', { name: 'Cancelar trámite' }).click()
  await page.getByRole('dialog').or(page.getByRole('alertdialog')).getByRole('button', { name: 'Cancelar trámite' }).click()
  await expect(page.getByText(`Trámite ${FOLIO} cancelado`)).toBeVisible()
  expect(cancelado).toBe(true)
})

test('#692 · con el trazo en manos del Director, dice por qué ya no se cancela', async ({ page }) => {
  const motivo = 'El trazo ya está con el Director. Para cancelarla, pídele que lo regrese o la rechace.'
  await abrir(page, tramite('por_autorizar', { puede: false, hasta: null, motivo }))
  await expect(page.getByText(motivo)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cancelar trámite' })).toHaveCount(0)
})
