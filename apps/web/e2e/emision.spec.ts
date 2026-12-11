import { expect, test, type Page } from '@playwright/test'
import { desgloseDerechos } from './desglose-pago'

import { sinBrincos } from './sinBrincos'

const FOLIO = 'CAT-2026-000007'
const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070d'
const detalle = (estado: string) => ({
  folio: FOLIO,
  tipo: 'cedula',
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: '0104000010100100200006',
  direccion: 'Benito Juárez 102',
  eventos: [{ de: 'pagado', a: 'por_autorizar', motivo: null, creado_en: '2026-11-13T10:00:00Z' }],
  requisitos: [],
})
const pago = {
  exento: false,
  ...desgloseDerechos('969.98'),
  conceptos: [{ descripcion: 'Cédula catastral', monto: '969.98' }],
  orden: { estado: 'pagada', fecha_limite: '2026-11-16T21:39:03Z' },
  cargos: [],
  recibo: { folio: 'REC-2026-0000001', uuid: UUID, cancelado: false },
}
const tarifas = {
  elementos: [{ tipo_tramite: 'cedula', concepto: 'Cédula catastral', monto: '969.98', unidad_cobro: 'MXN', vigencia_desde: '2026-01-01' }],
  total: 1,
}
const documento = { folio: 'CED-2026-000001', uuid: UUID, vigente_hasta: '2027-02-11', estado: 'vigente' }

/** `listo`: desde cuándo existe el documento (antes, 404 como mientras el worker lo genera). */
async function simularApi(page: Page, sesion: object, { estado, listo }: { estado: string; listo: Promise<void> }) {
  let actual = estado
  let hay = false
  void listo.then(() => (hay = true))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle(actual) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/pago`, (r) => r.fulfill({ json: pago }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: tarifas }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documento-emitido`, (r) =>
    hay
      ? r.fulfill({ json: documento })
      : r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No encontrado' } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/firmar`, (r) => {
    actual = 'emitido'
    return r.fulfill({ json: detalle('emitido') })
  })
}

const accion = (page: Page, nombre: RegExp) => page.getByRole('button', { name: nombre }).or(page.getByRole('link', { name: nombre }))

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'pago:pagar:propios'] }
const director = { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'cedula:firmar:todos'] }

test('RF-TRA-08 · la cédula aparece en su lugar cuando el worker termina', async ({ page }) => {
  let soltar = () => {}
  await simularApi(page, ciudadano, { estado: 'emitido', listo: new Promise<void>((r) => (soltar = r)) })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Generando y firmando tu cédula…')).toBeVisible()
  await sinBrincos(
    page,
    {
      panel: page.getByRole('heading', { name: 'Tu cédula' }),
      // Botón deshabilitado mientras se genera; enlace cuando ya está.
      descargar: accion(page, /Descargar cédula/),
      verificar: accion(page, /Verificar autenticidad/),
      historial: page.getByRole('heading', { name: 'Historial' }),
    },
    async () => {
      soltar()
      await expect(page.getByText('CED-2026-000001')).toBeVisible({ timeout: 8000 })
    },
  )
  await expect(page.getByRole('link', { name: /Descargar cédula/ })).toHaveAttribute('href', `/api/v1/tramites/${FOLIO}/documento-emitido/pdf`)
})

test('#703 · sin llave de firma, el Director ve por qué no puede firmar y sí puede devolver', async ({ page }) => {
  await simularApi(page, { ...director, tiene_llave_firma: false }, { estado: 'por_autorizar', listo: new Promise<void>(() => {}) })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const firmar = page.getByRole('button', { name: 'Firmar y emitir' })
  await expect(firmar).toBeDisabled()
  await expect(firmar).toHaveAccessibleDescription(/te falta tu llave de firma\. Pide al Administrador/)
  await expect(page.getByRole('button', { name: 'Devolver al Gestor' })).toBeEnabled()
})

test('RF-TRA-09 · firmar no mueve el expediente ni el historial', async ({ page }) => {
  await simularApi(page, director, { estado: 'por_autorizar', listo: new Promise<void>(() => {}) })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const firmar = page.getByRole('button', { name: 'Firmar y emitir' })
  await expect(firmar).toBeVisible()
  // #685: la barra del caso va arriba y, al emitirse, el caso se cierra y ella se quita: todo sube lo mismo. Lo que
  // no debe pasar es que el expediente y el historial se reacomoden entre sí.
  const expediente = page.getByRole('tab', { name: 'Expediente' })
  const historial = page.getByRole('heading', { name: 'Historial' })
  const antes = [(await expediente.boundingBox())!, (await historial.boundingBox())!]
  await firmar.click()
  await page.getByRole('dialog').getByRole('button', { name: 'Firmar y emitir' }).click()
  await expect(page.getByText('Generando y firmando el documento…')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Caso', exact: true })).toHaveCount(0)
  const despues = [(await expediente.boundingBox())!, (await historial.boundingBox())!]
  expect(despues[0].x).toBe(antes[0].x)
  expect(despues[1].x).toBe(antes[1].x)
  expect(Math.round(despues[0].y - antes[0].y)).toBe(Math.round(despues[1].y - antes[1].y))
})
