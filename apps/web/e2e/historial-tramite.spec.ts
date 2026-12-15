import { expect, test } from '@playwright/test'

// #1070: el historial del trámite (vista del personal) ordena lo que pasó a la misma hora por causa y efecto, y no
// pinta una línea «—» cuando no se sabe quién. API simulada.
const FOLIO = 'CAT-2026-000777'
const T = '2026-12-15T06:46:12.345Z'
const evento = (de: string | null, a: string, creado_en: string, quien: string | null) => ({ de, a, creado_en, quien, motivo: null })

test('#1070 · el documento aprobado va antes de «Por pagar» aunque compartan la hora, sin líneas «—»', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO,
        tipo: 'alta',
        estado: 'por_pagar',
        fecha_solicitud: '2026-12-15T06:40:00Z',
        fecha_limite: '2026-12-31',
        titular: 'DEMO CIU',
        clave: null,
        direccion: 'Calle Prueba 12',
        requisitos: [],
        eventos: [
          evento(null, 'recibido', '2026-12-15T06:40:00Z', 'Solicitante'),
          evento('recibido', 'en_revision', '2026-12-15T06:41:00Z', 'Solicitante'),
          evento('en_revision', 'por_pagar', T, 'Dos Gestor'),
        ],
      },
    }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({
      json: {
        asignado: 'Dos Gestor',
        mio: false,
        falta_aceptar: false,
        visitas: [],
        tipos_documento: [],
        movimientos: [{ tipo: 'reparto', de: null, a: 'Dos Gestor', por: null, motivo: null, creado_en: '2026-12-15T06:41:00Z' }],
      },
    }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) =>
    r.fulfill({
      json: [{
        documento_id: 1, clave: 'ESCRITURA', nombre: 'Escritura o título de propiedad', resultado: 'aprobado_manual',
        motivo: null, revisor: 'Dos Gestor', revisado_en: T, subido_en: '2026-12-15T06:40:30Z',
      }],
    }),
  )
  await page.goto(`/personal/bandeja/${FOLIO}`)

  const historial = page.getByRole('heading', { name: 'Historial', exact: true }).locator('..')
  const pasos = historial.getByRole('listitem')
  await expect(pasos.locator('p.font-semibold')).toHaveText([
    'Recibido', 'En revisión', /^Reparto automático/, 'Escritura o título de propiedad: aprobado.', 'Por pagar',
  ])
  await expect(historial.getByText('—', { exact: true })).toHaveCount(0)
})
