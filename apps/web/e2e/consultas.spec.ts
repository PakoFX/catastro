import { expect, test, type Page } from '@playwright/test'

// #923 (RF-CAS-07): «Hablar con un Gestor». API simulada, sin base.
const FOLIO = 'CAT-2026-000923'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'documento:subir:propios'] }
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }

const tramite = {
  folio: FOLIO, tipo: 'cedula', estado: 'en_revision', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12',
  titular: 'DEMO CIU', clave: null, direccion: 'Benito Juárez 102', eventos: [], requisitos: [],
  cancelacion: { puede: false, hasta: null, motivo: null },
}
const caso = { asignado: null, mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [], devolucion: null }

const mensaje = (id: number, del_personal: boolean, texto: string, extra: object = {}) => ({
  id, del_personal, texto, autor: del_personal ? 'Gestor del Catastro' : 'Tú', enlace: null, creado_en: '2026-12-11T16:00:00Z', ...extra,
})
const consulta = (extra: object = {}) => ({
  id: 7, folio: FOLIO, tipo: 'cedula', estado: 'abierta', solicitante: null, gestor: null, mia: false,
  creada_en: '2026-12-11T16:00:00Z', cerrada_en: null, nota_cierre: null, espera_gestor: true, ultimo_en: '2026-12-11T16:00:00Z',
  dias_sin_respuesta: 0, atrasada: false, mensajes_restantes: 4, mensajes: [mensaje(1, false, '¿Qué documento me falta?')],
  ...extra,
})

async function comoCiudadano(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
}

test('#956 · desde el asistente llega con el folio, escribe su duda con el aviso de datos y de espera, y espera su turno', async ({ page }) => {
  await comoCiudadano(page)
  let abiertas: object[] = []
  let cuerpo: unknown = null
  await page.route('**/api/v1/consultas?**', (r) => r.fulfill({ json: abiertas }))
  await page.route('**/api/v1/consultas', (r) => {
    if (r.request().method() !== 'POST') return r.fulfill({ json: abiertas })
    cuerpo = r.request().postDataJSON()
    abiertas = [consulta()]
    return r.fulfill({ status: 201, json: consulta() })
  })
  await page.route('**/api/v1/consultas/7', (r) => r.fulfill({ json: consulta() }))

  // #956: el expediente ya no ofrece la duda; se llega desde el asistente.
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await expect(page.getByLabel('Tu duda')).toHaveCount(0)
  await page.goto(`/mis-consultas?folio=${FOLIO}`)
  const panel = page.getByText(`Tu duda sobre ${FOLIO}`, { exact: true }).locator('..')
  await expect(panel.getByRole('note')).toContainText('No escribas datos personales')
  await expect(panel).toContainText('Puede tardar hasta 2 días hábiles')
  await panel.getByLabel('Tu duda').fill('  ¿Qué documento me falta?  ')
  await panel.getByRole('button', { name: 'Enviar mi duda' }).click()
  await expect(page).toHaveURL('/mis-consultas/7')
  expect(cuerpo).toEqual({ folio: FOLIO, texto: '¿Qué documento me falta?' })
  // Mientras el Gestor no conteste, no hay dónde escribir: se le dice que espere y cuánto.
  await expect(page.getByRole('note')).toContainText('No escribas datos personales')
  await expect(page.getByRole('list', { name: 'Mensajes' })).toContainText('¿Qué documento me falta?')
  await expect(page.getByRole('status').filter({ hasText: 'Te avisaremos por correo' })).toBeVisible()
  await expect(page.getByLabel('Tu mensaje')).toHaveCount(0)
  await expect(page.getByText('Esperando respuesta')).toBeVisible()

  // De vuelta, ya no ofrece otra sobre ese trámite: lleva a la abierta.
  await page.goto(`/mis-consultas?folio=${FOLIO}`)
  await expect(page.getByRole('link', { name: 'Síguela aquí' })).toHaveAttribute('href', '/mis-consultas/7')
  await expect(page.getByLabel('Tu duda')).toHaveCount(0)
})

test('#923 · con la respuesta del Gestor le toca escribir, ve el enlace sugerido y al llegar al tope ya no escribe', async ({ page }) => {
  await comoCiudadano(page)
  let actual = consulta({
    espera_gestor: false, mensajes_restantes: 1,
    mensajes: [mensaje(1, false, '¿Qué documento me falta?'), mensaje(2, true, 'La escritura. Súbela desde tu trámite.', { enlace: `/mis-tramites/${FOLIO}` })],
  })
  await page.route('**/api/v1/consultas/7', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/consultas/7/mensajes', (r) => {
    actual = consulta({ espera_gestor: true, mensajes_restantes: 0, mensajes: [...actual.mensajes, mensaje(3, false, 'Gracias')] })
    return r.fulfill({ json: actual })
  })
  await page.goto('/mis-consultas/7')
  await expect(page.getByText('Te respondieron')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Abrir la pantalla que te sugiere' })).toHaveAttribute('href', `/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Te queda 1 mensaje en esta consulta')).toBeVisible()
  await page.getByLabel('Tu mensaje').fill('Gracias')
  await page.getByRole('button', { name: 'Enviar', exact: true }).click()
  await expect(page.getByLabel('Tu mensaje')).toHaveCount(0)

  // Cerrada: dice la nota y que abra otra si tiene otra duda.
  actual = consulta({ estado: 'cerrada', cerrada_en: '2026-12-11T18:00:00Z', nota_cierre: 'Resuelta.', espera_gestor: false, mensajes_restantes: 0 })
  await page.reload()
  await expect(page.getByText(/Consulta cerrada el .*Resuelta\. Si tienes otra duda, abre otra consulta\./)).toBeVisible()
  await expect(page.getByLabel('Tu mensaje')).toHaveCount(0)
})

test('#923 · el Gestor ve la consulta atrasada en su lista y en la campana, contesta con un enlace y la cierra', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [] }))
  const atrasada = consulta({ solicitante: 'Ana Ciudadana', gestor: 'Gema Gestora', mia: true, dias_sin_respuesta: 3, atrasada: true,
    mensajes: [mensaje(1, false, '¿Qué documento me falta?', { autor: 'Ana Ciudadana' })] })
  let actual = atrasada
  const enviados: unknown[] = []
  await page.route('**/api/v1/consultas?**', (r) => r.fulfill({ json: [actual] }))
  await page.route('**/api/v1/consultas/7', (r) => r.fulfill({ json: actual }))
  await page.route('**/api/v1/consultas/7/mensajes', (r) => {
    enviados.push(r.request().postDataJSON())
    actual = { ...actual, espera_gestor: false, dias_sin_respuesta: null, atrasada: false }
    return r.fulfill({ json: actual })
  })
  await page.route('**/api/v1/consultas/7/cierre', (r) => {
    enviados.push(r.request().postDataJSON())
    actual = { ...actual, estado: 'cerrada', cerrada_en: '2026-12-11T18:00:00Z', nota_cierre: 'Resuelta.' }
    return r.fulfill({ json: actual })
  })

  await page.goto('/personal/consultas')
  const fila = page.getByRole('row', { name: /Consulta sobre/ })
  await expect(fila).toContainText('Atrasada')
  await expect(fila.getByText('Sin respuesta desde hace 3 días hábiles')).toHaveClass(/\btext-destructive\b/)
  await expect(fila).toContainText('Ana Ciudadana')

  await page.getByRole('button', { name: /Notificaciones, hay consultas por contestar/ }).click()
  await page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('link', { name: new RegExp(`Consulta atrasada · ${FOLIO}`) }).click()
  await expect(page).toHaveURL('/personal/consultas/7')
  await expect(page.getByRole('list', { name: 'Mensajes' })).toContainText('Ana Ciudadana')

  await page.getByLabel('Tu respuesta').fill('Te falta la escritura.')
  await page.getByLabel('Enlace a una pantalla del portal (opcional)').fill('/tramites/cedula')
  await page.getByRole('button', { name: 'Enviar respuesta' }).click()
  await expect.poll(() => enviados.length).toBe(1)
  expect(enviados[0]).toEqual({ texto: 'Te falta la escritura.', enlace: '/tramites/cedula' })

  await page.getByLabel('Nota (opcional)').fill('Resuelta.')
  await page.getByRole('button', { name: 'Cerrar consulta' }).click()
  await expect.poll(() => enviados.length).toBe(2)
  expect(enviados[1]).toEqual({ nota: 'Resuelta.' })
  await expect(page.getByRole('button', { name: 'Cerrar consulta' })).toHaveCount(0)
  await expect(page.getByText('Cerrada', { exact: true })).toBeVisible()
})

test('#975 · con el trámite todavía en recibido, la consulta no muestra el formulario y dice por qué', async ({ page }) => {
  await comoCiudadano(page)
  await page.unroute(`**/api/v1/tramites/${FOLIO}`)
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: { ...tramite, estado: 'recibido' } }))
  await page.route('**/api/v1/consultas', (r) => r.fulfill({ json: [] }))
  await page.goto(`/mis-consultas?folio=${FOLIO}`)
  await expect(page.getByRole('status').filter({ hasText: 'Todavía no puedes escribirle a un Gestor' })).toBeVisible()
  await expect(page.getByLabel('Tu duda')).toHaveCount(0)
})
