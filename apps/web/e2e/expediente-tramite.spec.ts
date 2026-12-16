import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// Expediente del ciudadano en «Mis trámites» (RF-DOC-01). API simulada, sin base.
const FOLIO = 'CAT-2026-000292'

const ciudadano = { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'documento:subir:propios'] }
const caso = {
  asignado: null,
  mio: false,
  motivo_cambio: null,
  porcentaje: null,
  transmite: null,
  clave_solicitada: null,
  causa_baja: null,
  falta_aceptar: false,
  visitas: [],
  tipos_documento: [],
}
const requisito = (clave: string, nombre: string, obligatorio: boolean) => ({ clave, nombre, obligatorio, condicion: null, documento: null })
const alta = {
  folio: FOLIO,
  tipo: 'alta',
  estado: 'recibido',
  fecha_solicitud: '2026-12-09T15:00:00Z',
  fecha_limite: '2027-01-12',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Benito Juárez 102',
  eventos: [{ de: null, a: 'recibido', motivo: null, creado_en: '2026-12-09T15:00:00Z', quien: 'Solicitante' }],
  cancelacion: { puede: true, hasta: null, motivo: null },
  requisitos: [requisito('INE', 'Identificación oficial', true), requisito('CARTA_PODER', 'Carta poder', false)],
}

async function simularApi(page: Page, detalle: () => object) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: ciudadano }))
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle() }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/recibos`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
}

const problema = (status: number, cuerpo: object) => ({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, ...cuerpo }) })
/** DIO-8: la INE se sube en su diálogo (dos fotos o un PDF). Los demás documentos tienen su selector en el renglón. */
async function subirInePdf(page: Page, archivo: { name: string; mimeType: string; buffer: Buffer }) {
  await page.getByRole('button', { name: 'Subir Identificación oficial' }).click()
  await page.getByRole('dialog').locator('input[accept*="pdf"]').setInputFiles(archivo)
  await expect(page.getByRole('dialog')).toHaveCount(0)
}
const foto = { name: 'ine.heic', mimeType: 'image/heic', buffer: Buffer.from('ftypheic') }

test('RF-DOC-08 · en un trámite anterior a #986, la INE de Mi identidad cubre el requisito sin subirla otra vez', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, requisitos: [
    { ...alta.requisitos[0], documento: { id: 1, estado: 'pendiente', mime: 'application/pdf', bytes: 1200, subido_en: '2026-12-09T15:05:00Z', de_mi_identidad: true } },
    alta.requisitos[1],
  ] }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText(/Ya lo entregaste en «Mi identidad»/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enviar a revisión' })).toBeEnabled()
})

test('#986 · la constancia sin documentos se envía sola y sigue el pago', async ({ page }) => {
  let estado = 'recibido'
  let aceptada = false
  const actual = () => ({ ...alta, tipo: 'no_adeudo', estado, predial: 'al_corriente', requisitos: [] })
  await simularApi(page, actual)
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, falta_aceptar: !aceptada } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-revision`, (r) => {
    estado = 'por_pagar'
    return r.fulfill({ json: actual() })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Este trámite no pide documentos.', { exact: true })).toBeVisible()
  await expect(page.getByText('PDF, JPG o PNG de hasta 15 MB.')).toHaveCount(0)
  await expect(page.getByText(/Acepta tu solicitud con el código de tu correo/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enviar solicitud' })).toBeDisabled()

  aceptada = true
  await page.reload()
  await expect(page.getByText(/No hay documentos que revisar/)).toBeVisible()
  await page.getByRole('button', { name: 'Enviar solicitud' }).click()
  await expect(page.getByText(`Trámite ${FOLIO} enviado: ya puedes pagarlo`)).toBeVisible()
  await expect(page.getByText('Por pagar', { exact: true }).first()).toBeVisible()
})

test('#918 · la escritura aprobada en un trámite anterior del predio ya viene y dice de cuál', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, tipo: 'cedula', requisitos: [
    { ...requisito('ESCRITURA', 'Escritura o título de propiedad', true), documento: {
      id: 2, estado: 'pendiente', mime: 'application/pdf', bytes: 1200, subido_en: '2026-11-02T15:05:00Z', de_mi_identidad: false, tomado_de: 'CAT-2026-000101',
    } },
  ] }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Ya lo entregaste en el trámite CAT-2026-000101. El Gestor lo revisará en este trámite.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enviar a revisión' })).toBeEnabled()
})

test('#991 · RF-DOC-01 · la cédula completa se puede enviar sin bajar al expediente', async ({ page }, testInfo) => {
  await page.setViewportSize(testInfo.project.name === 'telefono' ? { width: 360, height: 640 } : { width: 1280, height: 720 })
  const documento = { estado: 'pendiente', mime: 'application/pdf', bytes: 1200, subido_en: '2026-12-09T15:05:00Z' }
  await simularApi(page, () => ({
    ...alta,
    tipo: 'cedula',
    requisitos: [
      { ...alta.requisitos[0], documento: { ...documento, id: 1 } },
      { ...requisito('ESCRITURA', 'Escritura o título de propiedad', true), documento: { ...documento, id: 2 } },
    ],
  }))

  await page.goto(`/mis-tramites/${FOLIO}`)
  const enviar = page.getByRole('button', { name: 'Enviar a revisión' })
  await expect(enviar).toBeEnabled()
  await expect(enviar).toBeInViewport({ ratio: 1 })
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
})

test('La campana avisa al ciudadano cuando su trámite ya se puede pagar', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, estado: 'por_pagar' }))
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const porPagar = new URL(r.request().url()).searchParams.get('estado') === 'por_pagar'
    const elementos = porPagar ? [{ ...alta, estado: 'por_pagar' }] : []
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.goto('/mis-tramites')
  await page.getByRole('button', { name: 'Notificaciones, hay trámites que necesitan tu atención' }).click()
  await page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('link', { name: new RegExp(`Ya puedes pagar · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/mis-tramites/${FOLIO}`)
})

test('La campana avisa al ciudadano cuando le rechazan el trámite, igual que el correo', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, estado: 'rechazado' }))
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const rechazado = new URL(r.request().url()).searchParams.get('estado') === 'rechazado'
    const elementos = rechazado ? [{ ...alta, estado: 'rechazado' }] : []
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.goto('/mis-tramites')
  await page.getByRole('button', { name: 'Notificaciones, hay trámites que necesitan tu atención' }).click()
  await page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('link', { name: new RegExp(`Tu trámite fue rechazado · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/mis-tramites/${FOLIO}`)
})

test('La notificación ciudadana de observaciones abre el motivo del rechazo', async ({ page }) => {
  const rechazado = {
    id: 1, estado: 'rechazado', mime: 'application/pdf', bytes: 1200,
    subido_en: '2026-12-09T15:05:00Z', motivo_rechazo: 'La identificación está borrosa.',
  }
  await simularApi(page, () => ({ ...alta, estado: 'observaciones', requisitos: [
    { ...alta.requisitos[0], documento: rechazado }, alta.requisitos[1],
  ] }))
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const observaciones = new URL(r.request().url()).searchParams.get('estado') === 'observaciones'
    const elementos = observaciones ? [{ ...alta, estado: 'observaciones' }] : []
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.goto('/mis-tramites')
  const campana = page.getByRole('button', { name: 'Notificaciones, hay trámites que necesitan tu atención' })
  await campana.click()
  const dialogo = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(dialogo).not.toHaveAttribute('aria-modal', 'true')
  await expect(page.getByRole('heading', { name: 'Mis trámites', level: 1 })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(campana).toBeFocused()
  await expect(dialogo).toHaveCount(0)
  await campana.press('Enter')
  await dialogo.getByRole('link', { name: new RegExp(`Hay observaciones · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('La identificación está borrosa.')).toBeVisible()
  // #1121: solo «Motivo:» en negritas y rojo; el texto del motivo, en el color normal.
  const motivo = page.getByText('La identificación está borrosa.')
  const etiqueta = motivo.locator('strong', { hasText: 'Motivo:' })
  await expect(etiqueta).toHaveCSS('font-weight', '700')
  const [colorTexto, colorEtiqueta] = await Promise.all([motivo.evaluate((e) => getComputedStyle(e).color), etiqueta.evaluate((e) => getComputedStyle(e).color)])
  expect(colorTexto).not.toBe(colorEtiqueta)
  await expect(page.getByRole('button', { name: 'Subir versión corregida Identificación oficial' })).toBeVisible()
})

test('DIO-10 · RF-DOC-01 · un archivo con formato no válido dice qué formatos se aceptan', async ({ page }) => {
  await simularApi(page, () => alta)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) =>
    r.fulfill(problema(422, { type: 'validacion-fallida', title: 'Hay datos por corregir', campos: { archivo: 'Solo se aceptan PDF, JPG o PNG' } })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  const entrada = page.locator('input[type="file"]').first()
  await expect(entrada).toHaveAttribute('accept', '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png')
  await entrada.setInputFiles(foto)
  await expect(page.getByText('Solo se aceptan PDF, JPG o PNG', { exact: true })).toBeVisible()
  await expect(page.getByText('Hay datos por corregir')).toHaveCount(0)
})

test('DIO-10 · RF-DOC-01 · un conflicto sin campos dice su motivo', async ({ page }) => {
  await simularApi(page, () => alta)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) =>
    r.fulfill(problema(409, { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', detail: 'Ese documento ya está en revisión' })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  await page.locator('input[type="file"]').first().setInputFiles(foto)
  await expect(page.getByText('Ese documento ya está en revisión', { exact: true })).toBeVisible()
})

test('DIO-11 · RF-DOC-01 · con lo obligatorio completo sube la carta poder y lo envía a revisión', async ({ page }) => {
  const documento = (id: number) => ({ id, estado: 'en_revision_manual', mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' })
  const subidos = new Set<string>()
  let estado = 'recibido'
  // #994: el ciudadano ve el motivo de las observaciones y no repite el mismo estado seguido; se alternan.
  const eventos = Array.from({ length: 20 }, (_, i) => ({
    ...alta.eventos[0], a: i % 2 ? 'observaciones' : 'en_revision', motivo: `Movimiento anterior ${i + 1}`,
  }))
  const actual = () => ({ ...alta, estado, eventos, requisitos: alta.requisitos.map((r, i) => ({ ...r, documento: subidos.has(r.clave) ? documento(i + 1) : null })) })
  await simularApi(page, actual)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) => {
    subidos.add(subidos.has('INE') ? 'CARTA_PODER' : 'INE')
    return r.fulfill({ json: actual() })
  })
  let envios = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-revision`, (r) => {
    envios++
    estado = 'en_revision'
    return r.fulfill({ json: actual() })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  const enviar = page.getByRole('button', { name: 'Enviar a revisión' })
  const expediente = page.getByRole('heading', { name: 'Expediente' })
  const cancelar = page.getByRole('button', { name: 'Cancelar trámite' })
  const aviso = page.locator('p[role="status"]')
  const pdf = { name: 'doc.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4') }
  await expect(enviar).toBeDisabled()
  await expect(page.getByText('Movimiento anterior 20')).toBeVisible()
  expect((await enviar.boundingBox())!.y).toBeLessThan((await expediente.boundingBox())!.y)
  // #1048: en escritorio, arriba a la derecha, sobre el Historial y en su misma columna.
  if (page.viewportSize()!.width >= 768) {
    const historial = (await page.getByRole('heading', { name: 'Historial', exact: true }).boundingBox())!
    const boton = (await enviar.boundingBox())!
    expect(boton.y).toBeLessThan(historial.y)
    expect(boton.x).toBeGreaterThanOrEqual(historial.x - 24)
    expect(boton.x).toBeGreaterThan((await expediente.boundingBox())!.x + 200)
  }

  // Completar lo obligatorio activa el botón y cambia el aviso sin mover nada de la columna ni sacar el trámite de «Recibido».
  await sinBrincos(page, { expediente }, async () => {
    await subirInePdf(page, pdf)
    await expect(enviar).toBeEnabled()
  })
  await expect(aviso).toContainText('Tu expediente está listo para enviar.')
  await expect(cancelar).toBeVisible()
  // RF-TRA-03: el acuse sale hasta enviar el expediente.
  await expect(page.getByText(/acuse de recibo/)).toHaveCount(0)

  // El opcional todavía se puede subir; entregado, ya no se menciona (#989: ni se habla de la carta poder).
  const opcional = page.getByText('Si necesitas un opcional, súbelo antes', { exact: false })
  await expect(opcional).toBeVisible()
  await page.locator('input[type="file"]').first().setInputFiles(pdf)
  await expect(page.getByRole('link', { name: 'Ver archivo de Carta poder' })).toBeVisible()
  await expect(opcional).toHaveCount(0)
  await expect(enviar).toBeEnabled()

  await enviar.click()
  await expect(page.getByText(`Trámite ${FOLIO} enviado a revisión`)).toBeVisible()
  await expect(enviar).toHaveCount(0)
  expect(envios).toBe(1)
})

test('DIO-11 · si la API no deja enviarlo, el aviso dice qué falta', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, requisitos: [requisito('CARTA_PODER', 'Carta poder', false)] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-revision`, (r) =>
    r.fulfill(problema(409, { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', detail: 'Falta subir: Identificación oficial' })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  await page.getByRole('button', { name: 'Enviar a revisión' }).click()
  await expect(page.getByText('Falta subir: Identificación oficial', { exact: true })).toBeVisible()
})

test('DIO-11 · RF-TRA-12 · la constancia no se envía hasta aceptarla', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, tipo: 'no_adeudo', requisitos: [requisito('CARTA_PODER', 'Carta poder', false)] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, falta_aceptar: true } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const ayuda = page.getByText('Acepta tu solicitud con el código de tu correo', { exact: false })
  const enviar = page.getByRole('button', { name: 'Enviar a revisión' })
  await expect(ayuda).toBeVisible()
  await expect(enviar).toBeDisabled()
  const texto = (await ayuda.boundingBox())!
  expect((await enviar.boundingBox())!.y - (texto.y + texto.height)).toBeLessThanOrEqual(10)
})

test('#676 · el código de la constancia no se da por enviado y un doble clic manda uno solo', async ({ page }) => {
  await page.clock.install()
  let envios = 0
  await simularApi(page, () => ({ ...alta, tipo: 'no_adeudo', requisitos: [requisito('CARTA_PODER', 'Carta poder', false)] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, falta_aceptar: true } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/aceptacion/codigo`, (r) => {
    envios++
    return r.fulfill({ status: 202, body: '' })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Pide tu código de 6 dígitos', { exact: false })).toBeVisible()
  await expect(page.getByText('Te mandamos un código', { exact: false })).toHaveCount(0)

  const pedir = page.getByRole('button', { name: 'Enviar código' })
  await pedir.dblclick()
  await expect(page.getByText('Te mandamos un código de 6 dígitos', { exact: false })).toBeVisible()
  await expect(pedir).toBeDisabled()
  await expect(page.getByText('Puedes pedir otro en', { exact: false })).toBeVisible()
  expect(envios).toBe(1)

  await page.clock.runFor(61_000)
  await expect(pedir).toBeEnabled()
})

const enRevision = (cancelacion: object) => ({
  ...alta,
  estado: 'en_revision',
  eventos: [...alta.eventos, { de: 'recibido', a: 'en_revision', motivo: null, creado_en: '2026-12-09T18:12:00Z', quien: 'Solicitante' }],
  cancelacion,
})

test('DIO-12 · en revisión dice la hora límite, y el botón desaparece cuando un Gestor toma el caso', async ({ page }) => {
  await page.clock.install()
  let tomado = false
  const motivo = 'Ya lo está revisando un Gestor y ya no puedes cancelarlo aquí. Si ya no lo necesitas, acude a la ventanilla de Catastro.'
  await simularApi(page, () => enRevision(tomado ? { puede: false, hasta: null, motivo } : { puede: true, hasta: '2026-12-09T19:12:00Z', motivo: null }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const cancelar = page.getByRole('button', { name: 'Cancelar trámite' })
  await expect(cancelar).toBeVisible()
  await expect(page.getByText('Puedes cancelarlo hasta las 13:12', { exact: false })).toBeVisible()

  // Sin recargar: la pantalla vuelve a consultar sola.
  await sinBrincos(page, { historial: page.getByRole('heading', { name: 'Historial' }), bloque: page.locator('div[role="status"]').filter({ hasText: /Gestor/ }) }, async () => {
    tomado = true
    await page.clock.runFor(31_000)
    await expect(page.getByText(motivo)).toBeVisible()
  })
  await expect(cancelar).toHaveCount(0)
})

test('DIO-12 · si el Gestor lo tomó justo antes, el diálogo dice por qué no se canceló', async ({ page }) => {
  await simularApi(page, () => enRevision({ puede: true, hasta: '2026-12-09T19:12:00Z', motivo: null }))
  await page.route(`**/api/v1/tramites/${FOLIO}/cancelar`, (r) =>
    r.fulfill(problema(409, { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', detail: 'Ya lo está revisando un Gestor' })),
  )
  await page.goto(`/mis-tramites/${FOLIO}`)
  await page.getByRole('button', { name: 'Cancelar trámite' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Cancelar trámite' }).click()
  await expect(page.getByRole('dialog').getByText('Ya lo está revisando un Gestor')).toBeVisible()
})

test('DIO-13 · RF-DOC-04 · el expediente dice si el predio está al corriente, sin pedir el recibo', async ({ page }) => {
  let predial: string | null = 'al_corriente'
  await simularApi(page, () => ({ ...alta, tipo: 'cedula', predial }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Al corriente', { exact: true })).toBeVisible()
  await expect(page.getByText('Sin pagos pendientes. No hace falta el recibo.')).toBeVisible()
  await expect(page.locator('input[type="file"]')).toHaveCount(alta.requisitos.length - 1) // el predial no tiene «Subir» y la INE abre su diálogo
  predial = 'con_adeudo'
  await page.reload()
  await expect(page.getByText('Con adeudo', { exact: true })).toBeVisible()
  await expect(page.getByText('Hay bimestres por pagar. No hace falta el recibo.')).toBeVisible()
  predial = null // alta, o un predio que quien consulta no puede ver
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Expediente' })).toBeVisible()
  await expect(page.getByText('Predial', { exact: true })).toHaveCount(0)
})

test('DIO-15 · RF-DOC-01 · el alta ofrece el plano topográfico como opcional, con lo que debe traer', async ({ page }) => {
  const condicion = 'Con vértices en coordenadas UTM, rumbos, distancias y colindancias. PDF, JPG o PNG. Si no lo tienes, las medidas se toman en la visita.'
  const plano = { ...requisito('PLANO_TOPOGRAFICO', 'Plano topográfico con cuadro de construcción', false), condicion }
  let tipo: string | undefined
  await simularApi(page, () => ({ ...alta, requisitos: [...alta.requisitos, plano] }))
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) => {
    tipo = /name="tipo"\s+([A-Z_]+)/.exec(r.request().postDataBuffer()?.toString('latin1') ?? '')?.[1]
    return r.fulfill({ json: { ...alta, requisitos: [...alta.requisitos, plano] } })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('Plano topográfico con cuadro de construcción (opcional)')).toBeVisible()
  await expect(page.getByText(condicion)).toBeVisible()
  const elegir = page.waitForEvent('filechooser')
  await page.getByRole('button', { name: 'Subir Plano topográfico con cuadro de construcción' }).click()
  await (await elegir).setFiles({ name: 'plano.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4') })
  await expect(page.getByText('Plano topográfico con cuadro de construcción: recibido')).toBeVisible()
  expect(tipo).toBe('PLANO_TOPOGRAFICO')
})

test('#635 · RF-DOC-01 · antes de enviarlo, lo subido se cambia o se quita; ya enviado, no', async ({ page }) => {
  const documento = (id: number, estado: string) => ({ id, estado, mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' })
  let estado = 'recibido'
  let conCarta = true
  const estadoDoc = () => (estado === 'recibido' ? 'pendiente' : 'en_revision_manual')
  const actual = () => ({
    ...alta,
    estado,
    requisitos: [
      { ...alta.requisitos[0], documento: documento(1, estadoDoc()) },
      { ...alta.requisitos[1], documento: conCarta ? documento(2, estadoDoc()) : null },
    ],
  })
  await simularApi(page, actual)
  let quitados = 0
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/2`, (r) => {
    if (r.request().method() !== 'DELETE') return r.fallback()
    quitados++
    conCarta = false
    return r.fulfill({ json: actual() })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-revision`, (r) => {
    estado = 'en_revision'
    return r.fulfill({ json: actual() })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)

  // Subido pero sin enviar: no dice «En revisión» y se puede cambiar o quitar.
  await expect(page.getByText('Listo · falta enviar').first()).toBeVisible()
  await expect(page.getByText('En revisión')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Cambiar archivo Identificación oficial' })).toBeVisible()
  await page.getByRole('button', { name: 'Quitar Carta poder' }).click()
  await expect(page.getByText('Quitaste Carta poder')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Ver archivo de Carta poder' })).toHaveCount(0)
  expect(quitados).toBe(1)

  await page.getByRole('button', { name: 'Enviar a revisión' }).click()
  await expect(page.getByText(`Trámite ${FOLIO} enviado a revisión`)).toBeVisible()
  await expect(page.getByRole('button', { name: /^Quitar/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Cambiar archivo Identificación oficial' })).toHaveCount(0)
})

test('#993 · RF-CAS-02 · en observaciones lo corregido no se envía solo: se cambia, se quita o se manda con el botón', async ({ page }) => {
  const documento = (id: number, estado: string) => ({
    id, estado, mime: 'application/pdf', bytes: 1200, subido_en: '2026-12-09T15:05:00Z',
    motivo_rechazo: estado === 'rechazado' ? 'La identificación está borrosa.' : null,
  })
  let estado = 'observaciones'
  let ine = documento(1, 'rechazado')
  const actual = () => ({ ...alta, estado, requisitos: [{ ...alta.requisitos[0], documento: ine }] })
  await simularApi(page, actual)
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos`, (r) => {
    ine = documento(2, 'pendiente')
    return r.fulfill({ json: actual() })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos/2`, (r) => {
    ine = documento(1, 'rechazado')
    return r.fulfill({ json: actual() })
  })
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-revision`, (r) => {
    estado = 'en_revision'
    ine = documento(2, 'en_revision_manual')
    return r.fulfill({ json: actual() })
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  const enviar = page.getByRole('button', { name: 'Enviar a revisión' })
  const aviso = page.locator('p[role="status"]')
  await expect(enviar).toBeDisabled()
  await expect(page.getByText('Corrige los documentos que se indican para poder enviarlos.')).toBeVisible()

  const corregir = async () => {
    await page.getByRole('button', { name: 'Subir versión corregida Identificación oficial' }).click()
    await page.getByRole('dialog').locator('input[accept*="pdf"]').setInputFiles({ name: 'ine.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4') })
    await expect(page.getByRole('dialog')).toHaveCount(0)
  }
  await corregir()
  await expect(enviar).toBeEnabled()
  await expect(aviso).toContainText('Tus correcciones están listas para enviar.')
  await expect(page.getByRole('button', { name: 'Cambiar archivo Identificación oficial' })).toBeVisible()

  await page.getByRole('button', { name: 'Quitar Identificación oficial' }).click()
  await expect(enviar).toBeDisabled()
  await corregir()
  await enviar.click()
  await expect(page.getByText(`Trámite ${FOLIO} enviado a revisión`)).toBeVisible()
  await expect(enviar).toHaveCount(0)
})

// #1117: lo leído del ciudadano viene de la base: «Sin leer» arriba, «Leídas» abajo, se marca y desmarca sin abrirlo.
test('#1117 · la campana del ciudadano separa lo leído y lo marca sin abrirlo', async ({ page }) => {
  const OTRO = 'CAT-2026-000778'
  const estados: Record<string, string> = { [FOLIO]: 'observaciones', [OTRO]: 'por_pagar' }
  let leidos = [{ folio: FOLIO, estado: 'observaciones' }]
  let todas: unknown = null
  await simularApi(page, () => alta)
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const estado = new URL(r.request().url()).searchParams.get('estado')
    const elementos = Object.entries(estados).filter(([, e]) => e === estado).map(([folio, e]) => ({ ...alta, folio, estado: e }))
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.route('**/api/v1/avisos/leidos', (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: leidos })
    todas = r.request().postDataJSON()
    leidos = Object.entries(estados).map(([folio, estado]) => ({ folio, estado }))
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/tramites/*/avisos/leido', (r) => {
    const folio = new URL(r.request().url()).pathname.split('/')[4]
    leidos = leidos.filter((l) => l.folio !== folio)
    if (r.request().method() === 'POST') leidos.push({ folio, estado: estados[folio] })
    return r.fulfill({ status: 204 })
  })
  await page.goto('/mis-tramites')
  await page.getByRole('button', { name: 'Notificaciones, hay trámites que necesitan tu atención' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Notificaciones' })
  const sinLeer = dialogo.getByRole('region', { name: /^Sin leer/ })
  const leidas = dialogo.getByRole('region', { name: /^Leídas/ })
  await expect(sinLeer.getByRole('link')).toHaveText([new RegExp(`Ya puedes pagar · ${OTRO}`)])
  await expect(leidas.getByRole('link')).toHaveText([new RegExp(`Hay observaciones · ${FOLIO}`)])

  await sinLeer.getByRole('button', { name: `Marcar ${OTRO} como leída` }).click()
  await expect(sinLeer).toHaveCount(0)
  await expect(leidas.getByRole('link')).toHaveCount(2)
  await expect(page.getByRole('button', { name: 'Notificaciones', exact: true })).toBeVisible()

  await leidas.getByRole('button', { name: `Marcar ${FOLIO} como no leída` }).click()
  await expect(sinLeer.getByRole('link')).toHaveText([new RegExp(`Hay observaciones · ${FOLIO}`)])

  await dialogo.getByRole('button', { name: 'Marcar todas como leídas' }).click()
  await expect(sinLeer).toHaveCount(0)
  expect(todas).toEqual({ folios: [FOLIO] })
})

test('El detalle ciudadano muestra «Ver mi predio en el mapa» cuando el trámite en revisión tiene predio_uuid', async ({ page }) => {
  const predioUuid = '01950000-0000-7000-8000-000000000001'
  let predio: string | null = predioUuid
  await simularApi(page, () => ({ ...enRevision({ puede: false, hasta: null, motivo: null }), predio_uuid: predio }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const enlace = page.getByRole('link', { name: 'Ver mi predio en el mapa' })
  await expect(enlace).toBeVisible()
  await expect(enlace).toHaveAttribute('href', new RegExp(`/mis-predios\\?predio=${predioUuid}`))

  predio = null
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Expediente' })).toBeVisible()
  await expect(enlace).toHaveCount(0)
})

test('#921 · el expediente dice en qué paso va el trámite y qué sigue, en palabras sencillas', async ({ page }) => {
  const eventos = [...alta.eventos, { de: 'por_pagar', a: 'pagado', motivo: null, creado_en: '2026-12-10T15:00:00Z', quien: 'Sistema' }]
  await simularApi(page, () => ({ ...alta, estado: 'pagado', eventos }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const pasos = page.getByRole('list', { name: 'Avance del trámite' })
  await expect(pasos.locator('[aria-current="step"]')).toContainText('Visita y trazo')
  const aviso = page.getByRole('status').filter({ hasText: 'Fecha límite de atención' })
  await expect(aviso).toContainText('visitará tu terreno para medirlo')
})

test('#921 · rechazado, el motivo va arriba y ya no se muestra la fecha límite ni los pasos', async ({ page }) => {
  const eventos = [...alta.eventos, { de: 'en_revision', a: 'rechazado', motivo: 'La escritura es de otro predio', creado_en: '2026-12-10T15:00:00Z', quien: 'Gestor de casos' }]
  await simularApi(page, () => ({ ...alta, estado: 'rechazado', eventos, cancelacion: { puede: false, hasta: null, motivo: null } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const aviso = page.getByRole('status').filter({ hasText: 'El trámite no procede' })
  await expect(aviso).toContainText('Motivo: La escritura es de otro predio')
  await expect(aviso).not.toContainText('Fecha límite')
  await expect(page.getByRole('list', { name: 'Avance del trámite' })).toHaveCount(0)
})

test('#921 · la campana avisa al ciudadano de la visita a su predio, igual que el correo, y al abrirla se da por leída', async ({ page }) => {
  const pagada = { ...alta, estado: 'pagado' }
  await simularApi(page, () => pagada)
  const visita = { id: 4, programada: '2026-12-18T16:00:00Z', nota: null, procede: null, resultado: null, realizada_en: null }
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, visitas: [visita] } }))
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const elementos = new URL(r.request().url()).searchParams.get('estado') === 'pagado' ? [pagada] : []
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.goto('/mis-tramites')
  await page.getByRole('button', { name: 'Notificaciones, hay trámites que necesitan tu atención' }).click()
  const aviso = page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('link', { name: new RegExp(`Programamos una visita · ${FOLIO}`) })
  await expect(aviso).toContainText('Personal de Catastro irá a tu predio el')
  await aviso.click()
  await expect(page).toHaveURL(`/mis-tramites/${FOLIO}`)
  await expect(page.getByRole('button', { name: 'Notificaciones' })).toBeVisible()
})

test('#921 · vencido, lo que no se envió no se ve pendiente, y se puede pedir de nuevo', async ({ page }) => {
  const eventos = [...alta.eventos, { de: 'observaciones', a: 'vencido', motivo: 'Venció el plazo', creado_en: '2026-12-30T15:00:00Z', quien: 'Sistema' }]
  const documento = { id: 1, estado: 'pendiente', mime: 'application/pdf', bytes: 1200, subido_en: '2026-12-09T15:05:00Z' }
  await simularApi(page, () => ({ ...alta, tipo: 'cedula', estado: 'vencido', eventos, cancelacion: { puede: false, hasta: null, motivo: null },
    requisitos: [{ ...alta.requisitos[0], documento }, alta.requisitos[1]] }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...ciudadano, permisos: [...ciudadano.permisos, 'pago:pagar:propios'] } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByText('No se envió', { exact: true })).toBeVisible()
  await expect(page.getByText('Listo · falta enviar')).toHaveCount(0)
  await page.getByRole('link', { name: 'Pedirlo de nuevo' }).click()
  await expect(page).toHaveURL('/servicios/cedula')
})

test('#921 · lo que venció sin pagarse no muestra un recuadro de recibos vacío', async ({ page }) => {
  await simularApi(page, () => ({ ...alta, tipo: 'cedula', estado: 'vencido', cancelacion: { puede: false, hasta: null, motivo: null } }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { ...ciudadano, permisos: [...ciudadano.permisos, 'pago:pagar:propios'] } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  await expect(page.getByRole('heading', { name: 'Historial' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Recibos oficiales' })).toHaveCount(0)
})

// #1117: Kat pidió lo más reciente arriba: la campana del ciudadano no agrupa por tipo de aviso, va por fecha.
test('#1117 · la campana del ciudadano pone arriba el trámite más reciente', async ({ page }) => {
  const VIEJO = 'CAT-2026-000700'
  const NUEVO = 'CAT-2026-000799'
  const tramites = [
    { ...alta, folio: VIEJO, estado: 'observaciones', fecha_solicitud: '2026-12-01T15:00:00Z' },
    { ...alta, folio: NUEVO, estado: 'emitido', fecha_solicitud: '2026-12-15T15:00:00Z' },
  ]
  await simularApi(page, () => alta)
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const estado = new URL(r.request().url()).searchParams.get('estado')
    const elementos = tramites.filter((t) => t.estado === estado)
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })
  await page.route('**/api/v1/avisos/leidos', (r) => r.fulfill({ json: [] }))
  await page.goto('/mis-tramites')
  await page.getByRole('button', { name: /^Notificaciones/ }).click()
  const sinLeer = page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('region', { name: /^Sin leer/ })
  await expect(sinLeer.getByRole('link')).toHaveText([new RegExp(NUEVO), new RegExp(VIEJO)])
})
