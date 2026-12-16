import { expect, test, type Page } from '@playwright/test'

import type { VisitaTramiteOutput } from '../src/lib/api/modelos'

// #682, #684, #706: dos personas sobre el mismo trámite. API simulada.
const FOLIO = 'CAT-2026-000682'
const TRAMITE = `**/api/v1/tramites/${FOLIO}`
const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }
const director = { ...gestor, rol: 'DIR', permisos: ['tramite:ver:todos', 'cedula:firmar:todos'] }
const conflicto = (detail: string) => ({
  status: 409,
  contentType: 'application/problem+json',
  body: JSON.stringify({ type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', status: 409, detail }),
})

async function preparar(page: Page, sesion: object, estado = 'en_revision') {
  const s = { estado, asignado: null as string | null, mio: false, documento: 'en_revision_manual' }
  const detalle = () => ({
    folio: FOLIO, tipo: 'cedula', estado: s.estado, fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12', titular: 'DEMO CIU',
    clave: null, direccion: 'Benito Juárez 102', eventos: [], asignado: s.asignado, mio: s.mio,
    requisitos: [
      { clave: 'PREDIAL', nombre: 'Predial', obligatorio: true, condicion: null, documento: { id: 9, estado: s.documento, mime: 'application/pdf', bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' } },
    ],
  })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  // #1093: la campana del Director pide lo que espera su firma; vacío salvo que la prueba diga otra cosa.
  await page.route('**/api/v1/casos/por-autorizar', (r) => r.fulfill({ json: [] }))
  await page.route(TRAMITE, (r) => r.fulfill({ json: detalle() }))
  await page.route(`${TRAMITE}/caso`, (r) =>
    r.fulfill({ json: { asignado: s.asignado, mio: s.mio, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [], devolucion: null } }),
  )
  await page.route(`${TRAMITE}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/consultas?**', (r) => r.fulfill({ json: [] }))
  // La campana del Director pregunta por lo que espera su firma.
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  return { s, detalle }
}

test('#682 · si otro Gestor tomó el caso, se dice y la tarjeta se actualiza', async ({ page }) => {
  const { s } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/caso/tomar`, (r) => {
    s.asignado = 'Gema Gestora'
    return r.fulfill(conflicto('Este caso ahora lo lleva Gema Gestora'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Tomar caso' }).click()
  await expect(page.getByText('Este caso ahora lo lleva Gema Gestora')).toBeVisible()
  await expect(page.getByText('Gestor asignado: Gema Gestora.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Tomar caso' })).toHaveCount(0)
})

test('#682 · si otro Gestor ya aprobó el documento, se dice y el expediente se actualiza', async ({ page }) => {
  const { s } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => {
    s.documento = 'aprobado_manual'
    return r.fulfill(conflicto('Ese documento ya está aprobado'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Rechazar Predial' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('No se lee la fecha')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(page.getByText('Ese documento ya está aprobado')).toBeVisible()
  await expect(dialogo).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Aprobar Predial' })).toHaveCount(0)
})

test('#684 · revisar un documento de un caso libre avisa que ahora lo llevas', async ({ page }) => {
  const { s, detalle } = await preparar(page, gestor)
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => {
    Object.assign(s, { documento: 'aprobado_manual', asignado: 'Yo', mio: true })
    return r.fulfill({ json: detalle() })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Está libre.')).toBeVisible()
  await page.getByRole('button', { name: 'Aprobar Predial' }).click()
  // #766: aprobar se confirma.
  await page.getByRole('dialog').getByRole('button', { name: 'Aprobar' }).click()
  await expect(page.getByText('El caso estaba libre: ahora lo llevas tú')).toBeVisible()
  await expect(page.getByText('Lo llevas tú.', { exact: true })).toBeVisible()
})

test('#706 · si otro Director ya firmó, se dice y ya no se puede firmar', async ({ page }) => {
  const { s } = await preparar(page, director, 'por_autorizar')
  await page.route(`${TRAMITE}/firmar`, (r) => {
    s.estado = 'emitido'
    return r.fulfill(conflicto('trámite: no se puede «firmar» en estado «emitido»'))
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Firmar y emitir' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Firmar y emitir' }).click()
  await expect(page.getByText('Otro Director ya firmó este trámite')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Firmar y emitir' })).toHaveCount(0)
})

test('#683 · el inicio del Gestor dice qué casos le asignaron o le quitaron', async ({ page }) => {
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: gestor }))
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  const aviso = { folio: FOLIO, tipo: 'cedula', recibido: true, por: 'Dora Directora', lleva: 'Yo', motivo: 'Gema sale de vacaciones', creado_en: '2026-12-11T15:00:00Z' }
  await page.route('**/api/v1/casos/avisos', (r) =>
    r.fulfill({ json: [aviso, { ...aviso, folio: 'CAT-2026-000683', recibido: false, lleva: 'Gema Gestora' }] }),
  )
  await page.goto('/personal')
  await expect(page.getByText('Te lo asignó Dora Directora')).toBeVisible()
  await expect(page.getByText('Ahora lo lleva Gema Gestora')).toBeVisible()
  await expect(page.getByText('Gema sale de vacaciones').first()).toBeVisible()
  await expect(page.getByRole('link', { name: FOLIO })).toHaveAttribute('href', `/personal/bandeja/${FOLIO}`)
})

test('La campanita del Gestor abre el expediente corregido', async ({ page }) => {
  await preparar(page, gestor)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [{
    folio: FOLIO, tipo: 'cedula', recibido: true, documentos_corregidos: true, creado_en: '2026-12-11T15:00:00Z',
  }] }))
  await page.goto('/personal')
  await page.getByRole('button', { name: /Notificaciones, hay correcciones por revisar/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await lista.getByRole('button', { name: /^Trámites \(/ }).click()
  await expect(lista.getByRole('button', { name: /^Trámites \(/ })).toHaveAttribute('aria-pressed', 'true')
  await expect(lista).not.toHaveAttribute('aria-modal', 'true')
  await expect(page.getByRole('navigation', { name: 'Secciones' })).toBeVisible()
  await lista.getByRole('link', { name: new RegExp(`Correcciones enviadas · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
  await expect(lista).toHaveCount(0)
})

test('#916 · la campanita del Gestor avisa de los trámites nuevos, libres o que le tocaron por reparto', async ({ page }) => {
  await preparar(page, gestor)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [
    { folio: 'CAT-2026-000916', tipo: 'no_adeudo', recibido: false, por: null, lleva: null, motivo: null, nuevo: true, creado_en: '2026-12-12T15:00:00Z' },
    { folio: FOLIO, tipo: 'cedula', recibido: true, por: null, lleva: 'Yo', motivo: 'Reparto automático', nuevo: true, creado_en: '2026-12-12T14:00:00Z' },
  ] }))
  await page.goto('/personal')
  // El libre no es una asignación: no sale en «Asignaciones recientes».
  await expect(page.getByText('Ya no lo llevas: está libre')).toHaveCount(0)
  await page.getByRole('button', { name: /Notificaciones, hay trámites nuevos/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(lista.getByText('Constancia de no adeudo · está libre en la bandeja.')).toBeVisible()
  await expect(lista.getByText('Cédula catastral · te tocó por reparto.')).toBeVisible()
  await lista.getByRole('link', { name: /Trámite nuevo · CAT-2026-000916/ }).click()
  await expect(page).toHaveURL('/personal/bandeja/CAT-2026-000916')
})

test('#926 · el Director ve en su tablero y en la campana a quién pidió soltar un caso', async ({ page }) => {
  await preparar(page, { ...director, permisos: [...director.permisos, 'caso:reasignar:todos'] })
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/casos/solicitudes-soltar', (r) => r.fulfill({ json: [
    { folio: FOLIO, tipo: 'cedula', gestor_id: 7, gestor: 'Gema Gestora', abiertos: 6, motivo: 'Tengo demasiados casos', pedido_en: '2026-12-12T15:00:00Z' },
  ] }))
  await page.goto('/personal')
  const panel = page.getByRole('heading', { name: 'Solicitudes para soltar casos' }).locator('..')
  await expect(panel).toContainText('Gema Gestora · 6 casos abiertos')
  await expect(panel).toContainText('Tengo demasiados casos')
  await page.getByRole('button', { name: /Notificaciones, hay solicitudes para soltar casos/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await lista.getByRole('link', { name: new RegExp(`Solicitud para soltar · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
})

test('#927 · la campanita del Gestor avisa de sus casos urgentes con su fecha límite', async ({ page }) => {
  await preparar(page, gestor)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [
    { folio: FOLIO, tipo: 'cedula', recibido: true, por: null, lleva: null, motivo: null, urgente: true, creado_en: '2026-12-15T00:00:00Z' },
  ] }))
  await page.goto('/personal')
  // No es una asignación: no sale en «Asignaciones recientes».
  await expect(page.getByText('Te lo asignó el reparto automático')).toHaveCount(0)
  await page.getByRole('button', { name: /Notificaciones, hay casos urgentes/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(lista.getByText('Cédula catastral · vence el 15 de diciembre de 2026.')).toBeVisible()
  await lista.getByRole('link', { name: new RegExp(`Caso urgente · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
})

test('Dirección tiene campanita aunque su rol no revise documentos', async ({ page }) => {
  await preparar(page, director)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.goto('/personal')
  await page.getByRole('button', { name: 'Notificaciones', exact: true }).click()
  await expect(page.getByRole('dialog', { name: 'Notificaciones' }).getByText('No tienes notificaciones.')).toBeVisible()
})

test('#628 · antes de su fecha, la visita se mueve pero no se registra su resultado', async ({ page }) => {
  await preparar(page, gestor)
  await page.clock.install({ time: new Date('2026-12-16T15:00:00Z') })
  const visita = { id: 3, programada: '2026-12-16T16:00:00Z', nota: null, procede: null, resultado: null, realizada_en: null }
  await page.route(`${TRAMITE}/caso`, (r) =>
    r.fulfill({ json: { asignado: 'Yo', mio: true, falta_aceptar: false, visitas: [visita], tipos_documento: [], movimientos: [], devolucion: null } }),
  )
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('button', { name: 'Cambiar fecha de visita' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Registrar visita' })).toHaveCount(0)
  await page.clock.fastForward('01:00:00')
  await expect(page.getByRole('button', { name: 'Registrar visita' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cambiar fecha de visita' })).toBeVisible()
})

test('#1055 · una visita pasada se puede corregir y registrar al guardar la fecha', async ({ page }) => {
  await preparar(page, gestor)
  await page.clock.setFixedTime(new Date('2026-12-16T16:00:00Z'))
  const visitas: VisitaTramiteOutput[] = []
  const caso = { asignado: 'Yo', mio: true, falta_aceptar: false, visitas, tipos_documento: [], movimientos: [], devolucion: null }
  const visita = { id: 3, programada: '2026-12-15T16:00:00.000Z', nota: null, procede: null, resultado: null, realizada_en: null }
  const resultado = { procede: true, resultado: 'Coincide con la escritura' }
  await page.route(`${TRAMITE}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`${TRAMITE}/visitas`, (r) => {
    expect(r.request().postDataJSON()).toEqual({ fecha: visita.programada, nota: null })
    visitas.push(visita)
    return r.fulfill({ json: caso })
  })
  await page.route(`${TRAMITE}/visitas/3/resultado`, (r) => {
    expect(r.request().postDataJSON()).toEqual(resultado)
    visitas[0] = { ...visita, ...resultado, realizada_en: '2026-12-16T16:00:00Z' }
    return r.fulfill({ json: caso })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Programar visita' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Fecha y hora').fill('2026-12-15T10:00')
  await expect(dialogo.getByText(/Si la visita ya se hizo/)).toBeVisible()
  await dialogo.getByRole('button', { name: 'Programar' }).click()
  await expect(page.getByRole('button', { name: 'Cambiar fecha de visita' })).toBeVisible()
  await page.getByRole('button', { name: 'Registrar visita' }).click()
  await dialogo.getByRole('combobox').click()
  await page.getByRole('option', { name: 'Sí, procede' }).click()
  await dialogo.getByLabel('Qué se encontró').fill(resultado.resultado)
  await dialogo.getByRole('button', { name: 'Registrar' }).click()
  await expect(page.getByText('Visita registrada')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Registrar visita' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Programar visita' })).toBeVisible()
})

test('#859 · un rechazo por error se deshace y el documento vuelve a revisión', async ({ page }) => {
  const { s, detalle } = await preparar(page, gestor)
  s.documento = 'rechazado'
  await page.route(`${TRAMITE}/documentos/9/deshacer-rechazo`, (r) => {
    s.documento = 'en_revision_manual'
    return r.fulfill({ json: detalle() })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('button', { name: 'Aprobar Predial' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Deshacer rechazo de Predial' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Deshacer rechazo' }).click()
  await expect(page.getByText('Predial: vuelve a revisión')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Aprobar Predial' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Deshacer rechazo de Predial' })).toHaveCount(0)
})

test('#859 · en observaciones el rechazo ya no se deshace', async ({ page }) => {
  const { s } = await preparar(page, gestor, 'observaciones')
  s.documento = 'rechazado'
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Predial', { exact: true }).first()).toBeVisible()
  await expect(page.getByRole('button', { name: /Deshacer rechazo/ })).toHaveCount(0)
})

// #1049: rechazar ya no manda solo a observaciones; con todo revisado, el Gestor las envía juntas.
test('#1049 · con todo revisado y algo rechazado, el Gestor envía las observaciones juntas', async ({ page }) => {
  const { s, detalle } = await preparar(page, gestor)
  await page.goto(`/personal/bandeja/${FOLIO}`)
  // Con documentos por revisar todavía no se puede enviar.
  await expect(page.getByRole('button', { name: 'Aprobar Predial' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enviar observaciones' })).toHaveCount(0)

  s.documento = 'rechazado'
  let enviadas = false
  await page.route(`${TRAMITE}/enviar-observaciones`, (r) => {
    enviadas = true
    s.estado = 'observaciones'
    return r.fulfill({ json: detalle() })
  })
  await page.reload()
  // Sigue en revisión: el rechazo se puede deshacer y las observaciones esperan al Gestor.
  await expect(page.getByRole('button', { name: 'Deshacer rechazo de Predial' })).toBeVisible()
  await expect(page.getByText('Falta corregir: Predial.', { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Enviar observaciones' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Enviar observaciones' }).click()
  await expect(page.getByText('Observaciones enviadas al solicitante')).toBeVisible()
  expect(enviadas).toBe(true)
  await expect(page.getByRole('button', { name: 'Enviar observaciones' })).toHaveCount(0)
})

// #1037 y #1051: el Director ve en la campana los cobros por autorizar; al abrir el trámite se marca leído y el contador baja.
test('#1037 · #1051 · el cobro por autorizar llega a la campana del Director y deja de contar al abrirlo', async ({ page }) => {
  const dirCobros = { ...director, permisos: [...director.permisos, 'cobro:autorizar:todos'] }
  await preparar(page, dirCobros)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  let leido = false
  let marcado = 0
  await page.route('**/api/v1/casos/cobros-por-autorizar', (r) => r.fulfill({ json: [
    { folio: FOLIO, tipo: 'alta', gestor: 'Gema Gestora', monto: '1250.00', propuesto_en: '2026-12-14T16:00:00Z', leido },
  ] }))
  await page.route(`${TRAMITE}/avisos/leido`, (r) => {
    marcado += 1
    leido = true
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal')
  const campana = page.getByRole('button', { name: /Notificaciones, hay cobros por autorizar/ })
  await expect(campana).toContainText('1')
  await campana.click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(lista.getByText(/Alta de predio · \$1,250\.00 · lo propuso Gema Gestora/)).toBeVisible()
  await lista.getByRole('link', { name: new RegExp(`Cobro por autorizar · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
  // Abrir el trámite lo marca leído y la campana se actualiza sola, sin recargar.
  await expect.poll(() => marcado).toBeGreaterThan(0)
  await expect(page.getByRole('button', { name: 'Notificaciones', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Notificaciones', exact: true }).click()
  await expect(page.getByRole('dialog', { name: 'Notificaciones' }).getByRole('link', { name: /Cobro por autorizar.*\(leído\)/ })).toBeVisible()
})

// #1093: al Gestor le llega lo que pasa en sus casos (no solo asignaciones) y al Director, lo que espera su firma.
test('#1093 · la campana del Gestor avisa de la devolución del Director y no la confunde con una asignación', async ({ page }) => {
  await preparar(page, gestor)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [
    { folio: FOLIO, tipo: 'cedula', recibido: true, por: 'Dora Directora', motivo: 'Falta revisar la superficie', evento: 'devuelto', creado_en: '2026-12-15T15:00:00Z' },
    { folio: 'CAT-2026-000777', tipo: 'cedula', recibido: true, evento: 'emitido', leido: true, creado_en: '2026-12-15T14:00:00Z' },
    { folio: 'CAT-2026-000778', tipo: 'fusion', recibido: true, evento: 'pagado', creado_en: '2026-12-15T13:00:00Z' },
  ] }))
  await page.goto('/personal')
  await expect(page.getByText('Nadie te ha asignado ni quitado casos en los últimos 3 días.')).toBeVisible()
  const campana = page.getByRole('button', { name: /Notificaciones, hay novedades en tus casos/ })
  await expect(campana).toContainText('2')
  await campana.click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(lista.getByText('Cédula catastral · Dora Directora lo regresó para corregirlo. Motivo: Falta revisar la superficie')).toBeVisible()
  // Kat: lo que ya terminó no le pide nada al Gestor; el pago de un movimiento lo lleva directo a trazar.
  await expect(lista.getByRole('link', { name: /CAT-2026-000777/ })).toHaveCount(0)
  await expect(lista.getByRole('link', { name: /Ya puedes trazar · CAT-2026-000778/ })).toHaveAttribute('href', '/personal/bandeja/CAT-2026-000778?trazar=true')
  await lista.getByRole('link', { name: new RegExp(`El Director devolvió el caso · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
})

test('#1093 · el Director ve en la campana los trámites que esperan su firma', async ({ page }) => {
  await preparar(page, { ...director, permisos: [...director.permisos, 'cedula:firmar:todos'] })
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/casos/por-autorizar', (r) => r.fulfill({ json: [
    { folio: FOLIO, tipo: 'cedula', gestor: 'Gema Gestora', llego_en: '2026-12-15T16:00:00Z', leido: false },
  ] }))
  await page.goto('/personal')
  await page.getByRole('button', { name: /Notificaciones, hay trámites por firmar/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  await expect(lista.getByRole('button', { name: 'Por firmar (1)' })).toBeVisible()
  await expect(lista.getByText('Cédula catastral · lo lleva Gema Gestora.')).toBeVisible()
  await lista.getByRole('link', { name: new RegExp(`Por firmar · ${FOLIO}`) }).click()
  await expect(page).toHaveURL(`/personal/bandeja/${FOLIO}`)
})

// #1120: el aviso más nuevo va arriba en «Todas» y en cada pestaña, aunque otros sean de otro tipo o ya estén leídos.
test('#1120 · la campana ordena del aviso más reciente al más viejo', async ({ page }) => {
  await preparar(page, { ...director, permisos: [...director.permisos, 'documento:revisar:todos', 'cobro:autorizar:todos'] })
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/consultas?**', (r) => r.fulfill({ json: [] }))
  await page.route('**/api/v1/casos/cobros-por-autorizar', (r) => r.fulfill({ json: [
    { folio: 'CAT-2026-000030', tipo: 'fusion', gestor: null, monto: '500.00', propuesto_en: '2026-12-15T06:43:00Z', leido: false },
  ] }))
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [
    { folio: 'CAT-2026-000031', tipo: 'cedula', recibido: true, creado_en: '2026-12-15T06:36:00Z', leido: true },
    { folio: 'CAT-2026-000047', tipo: 'cedula', recibido: true, creado_en: '2026-12-16T04:35:00Z', leido: false },
    { folio: 'CAT-2026-000032', tipo: 'cedula', recibido: true, creado_en: '2026-12-14T04:55:00Z', leido: false },
  ] }))
  await page.goto('/personal')
  await page.getByRole('button', { name: /^Notificaciones, / }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  const folios = () => lista.getByRole('link').evaluateAll((ls) => ls.map((l) => /CAT-\d{4}-\d{6}/.exec(l.textContent ?? '')?.[0]))
  // #1117: primero «Sin leer» y luego «Leídas»; en cada grupo, del más reciente al más viejo.
  await expect.poll(folios).toEqual(['CAT-2026-000047', 'CAT-2026-000030', 'CAT-2026-000032', 'CAT-2026-000031'])
  await lista.getByRole('button', { name: /^Trámites \(/ }).click()
  await expect.poll(folios).toEqual(['CAT-2026-000047', 'CAT-2026-000032', 'CAT-2026-000031'])
})

// #1122: aprobar pide confirmación; el foco queda en «Aprobar» y Enter confirma, para revisar varios seguidos.
test('#1122 · aprobar un documento se confirma y Enter aprueba', async ({ page }) => {
  const { s, detalle } = await preparar(page, gestor)
  let revisiones = 0
  await page.route(`${TRAMITE}/documentos/9/revision`, (r) => {
    revisiones += 1
    s.documento = 'aprobado_manual'
    return r.fulfill({ json: detalle() })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Aprobar Predial' }).click()
  const dialogo = page.getByRole('dialog', { name: '¿Aprobar «Predial»?' })
  await expect(dialogo).toContainText('El solicitante verá que ya está aprobado.')
  expect(revisiones).toBe(0)
  // Cancelar no aprueba.
  await dialogo.getByRole('button', { name: 'Cancelar' }).click()
  await expect(dialogo).toHaveCount(0)
  expect(revisiones).toBe(0)
  await page.getByRole('button', { name: 'Aprobar Predial' }).click()
  await expect(dialogo.getByRole('button', { name: 'Aprobar' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.getByText('Predial: aprobado')).toBeVisible()
  expect(revisiones).toBe(1)
})

// #1138: si el ciudadano cancela mientras el Gestor tiene el caso abierto, se ve sin recargar y ya no dice «Te toca…».
test('#1138 · el caso cancelado por el ciudadano se actualiza solo en la Bandeja', async ({ page }) => {
  await page.clock.install()
  const { s } = await preparar(page, gestor)
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('status').filter({ hasText: 'Te toca: revisar 1 documento' })).toBeVisible()
  s.estado = 'cancelado'
  await page.clock.runFor(31_000)
  await expect(page.getByRole('status').filter({ hasText: 'Terminado: cancelado.' })).toBeVisible()
  await expect(page.getByText(/Te toca/)).toHaveCount(0)
})

// #1117: la campana del personal separa «Sin leer» y «Leídas»; cada aviso se marca o desmarca sin abrirlo.
test('#1117 · el Gestor marca avisos como leídos o no leídos sin abrirlos', async ({ page }) => {
  await preparar(page, gestor)
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  const leidos = new Set(['CAT-2026-000917'])
  let todas: unknown = null
  await page.route('**/api/v1/casos/avisos', (r) => r.fulfill({ json: [
    { folio: 'CAT-2026-000916', tipo: 'no_adeudo', recibido: false, por: null, lleva: null, motivo: null, nuevo: true, creado_en: '2026-12-12T15:00:00Z' },
    { folio: 'CAT-2026-000917', tipo: 'cedula', recibido: false, por: null, lleva: null, motivo: null, nuevo: true, creado_en: '2026-12-12T14:00:00Z' },
  ].map((a) => ({ ...a, leido: leidos.has(a.folio) })) }))
  await page.route('**/api/v1/tramites/*/avisos/leido', (r) => {
    const folio = new URL(r.request().url()).pathname.split('/')[4]
    if (r.request().method() === 'POST') leidos.add(folio)
    else leidos.delete(folio)
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/avisos/leidos', (r) => {
    todas = r.request().postDataJSON()
    leidos.add('CAT-2026-000916').add('CAT-2026-000917')
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal')
  await page.getByRole('button', { name: /Notificaciones, hay trámites nuevos, 1 sin leer/ }).click()
  const lista = page.getByRole('dialog', { name: 'Notificaciones' })
  const sinLeer = lista.getByRole('region', { name: /^Sin leer/ })
  const leidas = lista.getByRole('region', { name: /^Leídas/ })
  await expect(sinLeer.getByRole('link')).toHaveText([/CAT-2026-000916/])
  await expect(leidas.getByRole('link')).toHaveText([/CAT-2026-000917/])

  await leidas.getByRole('button', { name: 'Marcar CAT-2026-000917 como no leída' }).click()
  await expect(sinLeer.getByRole('link')).toHaveText([/CAT-2026-000916/, /CAT-2026-000917/])
  await expect(leidas).toHaveCount(0)

  await sinLeer.getByRole('button', { name: 'Marcar CAT-2026-000916 como leída' }).click()
  await expect(leidas.getByRole('link')).toHaveText([/CAT-2026-000916/])

  await lista.getByRole('button', { name: 'Marcar todas como leídas' }).click()
  await expect(sinLeer).toHaveCount(0)
  expect(todas).toEqual({ folios: ['CAT-2026-000917'] })
  await expect(page.getByRole('button', { name: 'Notificaciones', exact: true })).toBeVisible()
})
