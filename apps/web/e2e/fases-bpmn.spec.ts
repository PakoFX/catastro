import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'
import { datosMoral } from './datos-cuenta'

// Pantallas de los flujos corregidos (ADR-0007/0008): casos, identidad, predial, valores y cédula. API simulada.
const sesion = (page: Page, rol: string, permisos: string[], revisiones: object[] = []) => {
  void page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false, permisos } }))
  return page.route(`**/api/v1/tramites/${FOLIO}/documentos/revisiones`, (r) => r.fulfill({ json: revisiones }))
}

const FOLIO = 'CAT-2026-000888'
const tramite = (estado: string, tipo = 'cedula') => ({
  folio: FOLIO,
  tipo,
  estado,
  fecha_solicitud: '2026-11-13T09:23:35Z',
  fecha_limite: '2026-12-07',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  eventos: [],
  requisitos: [],
})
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
  tipos_documento: [{ clave: 'CROQUIS', nombre: 'Croquis de localización del predio municipal, ejido o institución pública' }],
}

test('RF-CAS-01/02 · el Gestor toma el caso y pide un documento', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision', 'baja') }))
  let pedido: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso**`, (r) =>
    r.fulfill({ json: r.request().url().endsWith('/tomar') ? { ...caso, asignado: 'DEMO GES', mio: true } : caso }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/documentos-solicitados`, (r) => {
    pedido = r.request().postDataJSON()
    return r.fulfill({ json: { ...caso, asignado: 'DEMO GES', mio: true } })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Tomar caso' }).click()
  await expect(page.getByText('Lo llevas tú.')).toBeVisible()
  await page.getByRole('button', { name: 'Pedir documento' }).click()
  await page.getByRole('combobox', { name: 'Documento' }).click()
  await page.getByRole('option', { name: 'Croquis' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Pedir un documento' })
  expect(await dialogo.evaluate((nodo) => nodo.scrollWidth <= nodo.clientWidth)).toBe(true)
  const valor = dialogo.getByRole('combobox', { name: 'Documento' }).locator('[data-slot=select-value]')
  expect(await valor.evaluate((nodo) => nodo.scrollHeight <= nodo.clientHeight && nodo.scrollWidth <= nodo.clientWidth)).toBe(true)
  await expect(dialogo.getByRole('button', { name: 'Pedir', exact: true })).toBeInViewport()
  await page.getByLabel('Para qué se necesita').fill('Para ubicarlo')
  await page.getByRole('button', { name: 'Pedir', exact: true }).click()
  await expect(page.getByText('Documento pedido')).toBeVisible()
  expect(pedido).toEqual({ clave: 'CROQUIS', motivo: 'Para ubicarlo' })
})

test('RF-DOC-07 · el historial de documentos muestra revisor y motivo', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos'], [
    {
      documento_id: 1,
      clave: 'INE',
      nombre: 'Identificación oficial',
      resultado: 'aprobado_manual',
      motivo: null,
      revisor: 'Dos Gestor',
      revisado_en: '2026-12-03T10:00:00Z',
      subido_en: '2026-12-02T10:00:00Z',
    },
    {
      documento_id: 2,
      clave: 'PREDIAL',
      nombre: 'Recibo predial',
      resultado: 'rechazado',
      motivo: 'El recibo está ilegible',
      revisor: 'Dos Gestor',
      revisado_en: '2026-12-03T11:00:00Z',
      subido_en: '2026-12-02T10:00:00Z',
    },
  ])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('observaciones') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, asignado: 'Uno Gestor' } }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  // #995: las revisiones van en el mismo historial, con quién y el motivo; ya no hay recuadro aparte.
  await expect(page.getByRole('heading', { name: 'Revisión de documentos' })).toHaveCount(0)
  const historial = page.getByRole('heading', { name: 'Historial', exact: true }).locator('..')
  await expect(historial.getByText('Recibo predial: rechazado.')).toBeVisible()
  await expect(historial.getByText('por Dos Gestor')).toHaveCount(2)
  await expect(page.getByText('El recibo está ilegible')).toBeVisible()
})

test('RF-MOR-02 · la persona moral ve qué documentos le faltan', async ({ page }) => {
  await sesion(page, 'MOR', ['predio:ver:propios'])
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({
      json: {
        probada: false,
        tipo_persona: 'moral',
        estado: 'observada',
        motivo: 'El poder no se lee',
        documentos: [
          { clave: 'PODER', nombre: 'Poder del representante', subido_en: '2026-11-13T09:23:35Z' },
          { clave: 'INE', nombre: 'Identificación oficial', subido_en: null },
        ],
        datos: datosMoral,
      },
    }),
  )
  await page.goto('/identidad')
  await expect(page.getByRole('alert')).toHaveText('El poder no se lee')
  await expect(page.getByRole('button', { name: /Subir de nuevo.*Poder/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Subir Identificación/ })).toBeVisible()
})

test('RF-MOR-02 · la persona moral corrige un documento observado y vuelve a revisión', async ({ page }) => {
  await sesion(page, 'MOR', ['predio:ver:propios'])
  const documentos = (poder: string) => [
    { clave: 'PODER', nombre: 'Poder del representante', subido_en: poder },
    { clave: 'INE', nombre: 'Identificación oficial', subido_en: '2026-11-13T09:23:35Z' },
  ]
  await page.route('**/api/v1/cuentas/identidad', (r) =>
    r.fulfill({
      json: { probada: false, tipo_persona: 'moral', estado: 'observada', motivo: 'El poder no se lee', documentos: documentos('2026-11-13T09:23:35Z'), datos: datosMoral },
    }),
  )
  let enviado = ''
  await page.route('**/api/v1/cuentas/identidad/documentos', (r) => {
    enviado = r.request().postData() ?? ''
    // Con todos los documentos, la API la regresa a revisión y quita el motivo.
    return r.fulfill({
      json: { probada: false, tipo_persona: 'moral', estado: 'por_revisar', motivo: null, documentos: documentos('2026-12-10T10:00:00Z'), datos: datosMoral },
    })
  })
  await page.goto('/identidad')
  await expect(page.getByText('Corrige tus documentos', { exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveText('El poder no se lee')

  const poder = page.getByRole('listitem').filter({ hasText: 'Poder del representante' })
  await poder.locator('input[type="file"]').setInputFiles({ name: 'poder.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n% poder\n') })

  await expect(page.getByText('Poder del representante: recibido')).toBeVisible()
  await expect(page.getByText('En revisión', { exact: true })).toBeVisible()
  await expect(page.getByText('Corrige tus documentos', { exact: true })).toHaveCount(0)
  await expect(page.getByText('El poder no se lee')).toHaveCount(0)
  await expect(poder.getByText('Recibido el', { exact: false })).toBeVisible()
  expect(enviado).toContain('name="tipo"\r\n\r\nPODER')
  expect(enviado).toContain('filename="poder.pdf"')
})

test('RF-PAG-09 · se eligen los bimestres más viejos y el total lo refleja', async ({ page }) => {
  const uuid = '0195f1c2-7d3e-7a00-8b1c-1234567890ab'
  await sesion(page, 'CIU', ['predio:ver:propios', 'pago:pagar:propios', 'tramite:solicitar:propios'])
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [{ uuid, clave: null, colonia: 'Centro', calle_frente: 'Zaragoza', numero_postal: '1', superficie_m2: '64.00', estado: 'activo', al_corriente: false, propio: true, cedula_folio: null, cedula_vence: null }] }),
  )
  await page.route(`**/api/v1/predios/${uuid}/recibos**`, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  let cuantos: unknown
  await page.route(`**/api/v1/predios/${uuid}/predial**`, (r) => {
    if (r.request().method() === 'POST') {
      cuantos = r.request().postDataJSON()
      return r.fulfill({ json: tramite('por_pagar', 'predial') })
    }
    const bimestres = [1, 2, 3].map((periodo) => ({ id: periodo, ejercicio: 2026, periodo, saldo: '105.50' }))
    return r.fulfill({ json: { bimestres, total: '316.50', folio_en_curso: null } })
  })
  await page.goto('/recibos')
  await expect(page.getByText('3 bimestres · $316.50')).toBeVisible()
  await page.getByLabel('Pagar hasta').click()
  await page.getByRole('option', { name: 'Predial 2026, bimestre 2' }).click()
  await expect(page.getByText('2 bimestres · $211.00')).toBeVisible()
  await page.getByRole('button', { name: 'Continuar al pago' }).click()
  await expect(page).toHaveURL(new RegExp(`/mis-tramites/${FOLIO}/pago`))
  expect(cuantos).toEqual({ cuantos: 2 })
})

test('#765 · orden predial viva permite cambiar bimestres sin mostrar «Mi orden venció»', async ({ page }) => {
  const uuid = '0195f1c2-7d3e-7a00-8b1c-1234567890ab'
  const nuevoFolio = 'CAT-2026-000999'
  await sesion(page, 'CIU', ['predio:ver:propios', 'pago:pagar:propios', 'tramite:solicitar:propios'])
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [{ uuid, clave: null, colonia: 'Centro', calle_frente: 'Zaragoza', numero_postal: '1', superficie_m2: '64.00', estado: 'activo', al_corriente: false, propio: true, cedula_folio: null, cedula_vence: null }] }),
  )
  await page.route(`**/api/v1/predios/${uuid}/recibos**`, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  let enviado: unknown
  await page.route(`**/api/v1/predios/${uuid}/predial**`, (r) => {
    if (r.request().method() === 'POST') {
      enviado = r.request().postDataJSON()
      return r.fulfill({ json: { ...tramite('por_pagar', 'predial'), folio: nuevoFolio } })
    }
    const bimestres = [1, 2, 3].map((periodo) => ({ id: periodo, ejercicio: 2026, periodo, saldo: '105.50' }))
    return r.fulfill({
      json: { bimestres, total: '316.50', folio_en_curso: FOLIO, orden_vencida: false, puede_cambiar_bimestres: true },
    })
  })
  await page.goto('/recibos')
  await expect(page.getByRole('link', { name: 'Continuar con el pago' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Mi orden venció: abrir otra' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Cambiar lo que voy a pagar' }).click()
  await page.getByLabel('Pagar hasta').click()
  await page.getByRole('option', { name: 'Predial 2026, bimestre 2' }).click()
  await page.getByRole('button', { name: 'Continuar al pago' }).click()
  await expect(page).toHaveURL(new RegExp(`/mis-tramites/${nuevoFolio}/pago`))
  expect(enviado).toEqual({ cuantos: 2 })
})

test('#765 · orden predial viva con cargo en curso oculta cambiar y «Mi orden venció»', async ({ page }) => {
  const uuid = '0195f1c2-7d3e-7a00-8b1c-1234567890ab'
  await sesion(page, 'CIU', ['predio:ver:propios', 'pago:pagar:propios'])
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [{ uuid, clave: null, colonia: 'Centro', calle_frente: 'Zaragoza', numero_postal: '1', superficie_m2: '64.00', estado: 'activo', al_corriente: false, propio: true, cedula_folio: null, cedula_vence: null }] }),
  )
  await page.route(`**/api/v1/predios/${uuid}/recibos**`, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route(`**/api/v1/predios/${uuid}/predial`, (r) => {
    const bimestres = [1, 2].map((periodo) => ({ id: periodo, ejercicio: 2026, periodo, saldo: '105.50' }))
    return r.fulfill({
      json: { bimestres, total: '211.00', folio_en_curso: FOLIO, orden_vencida: false, puede_cambiar_bimestres: false },
    })
  })
  await page.goto('/recibos')
  await expect(page.getByRole('link', { name: 'Continuar con el pago' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cambiar lo que voy a pagar' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Mi orden venció: abrir otra' })).toHaveCount(0)
})

test('#765 · orden predial vencida muestra «Mi orden venció: abrir otra»', async ({ page }) => {
  const uuid = '0195f1c2-7d3e-7a00-8b1c-1234567890ab'
  const nuevoFolio = 'CAT-2026-000998'
  await sesion(page, 'CIU', ['predio:ver:propios', 'pago:pagar:propios', 'tramite:solicitar:propios'])
  await page.route('**/api/v1/predios/mios', (r) =>
    r.fulfill({ json: [{ uuid, clave: null, colonia: 'Centro', calle_frente: 'Zaragoza', numero_postal: '1', superficie_m2: '64.00', estado: 'activo', al_corriente: false, propio: true, cedula_folio: null, cedula_vence: null }] }),
  )
  await page.route(`**/api/v1/predios/${uuid}/recibos**`, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  let enviado: unknown
  await page.route(`**/api/v1/predios/${uuid}/predial**`, (r) => {
    if (r.request().method() === 'POST') {
      enviado = r.request().postDataJSON()
      return r.fulfill({ json: { ...tramite('por_pagar', 'predial'), folio: nuevoFolio } })
    }
    const bimestres = [1, 2, 3].map((periodo) => ({ id: periodo, ejercicio: 2026, periodo, saldo: '105.50' }))
    return r.fulfill({
      json: { bimestres, total: '316.50', folio_en_curso: FOLIO, orden_vencida: true, puede_cambiar_bimestres: false },
    })
  })
  await page.goto('/recibos')
  await expect(page.getByRole('button', { name: 'Mi orden venció: abrir otra' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Continuar con el pago' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Mi orden venció: abrir otra' }).click()
  await expect(page).toHaveURL(new RegExp(`/mis-tramites/${nuevoFolio}/pago`))
  expect(enviado).toEqual({ cuantos: 3 })
})

for (const { exento, mensaje } of [
  { exento: true, mensaje: 'Este predio está exento del pago predial.' },
  { exento: false, mensaje: 'Estás al corriente: no hay predial por pagar.' },
]) {
  test(`RF-PAG-08 · ${exento ? 'exento' : 'sin adeudo'} no ofrece pagar predial`, async ({ page }) => {
    const uuid = '0195f1c2-7d3e-7a00-8b1c-1234567890ab'
    await sesion(page, 'CIU', ['predio:ver:propios', 'pago:pagar:propios'])
    await page.route('**/api/v1/predios/mios', (r) =>
      r.fulfill({ json: [{ uuid, clave: null, colonia: 'Centro', calle_frente: 'Zaragoza', numero_postal: '1', superficie_m2: '64.00', estado: 'activo', al_corriente: true, propio: true, cedula_folio: null, cedula_vence: null }] }),
    )
    await page.route(`**/api/v1/predios/${uuid}/recibos**`, (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.route(`**/api/v1/predios/${uuid}/predial`, (r) => r.fulfill({ json: { bimestres: [], total: '0.00', folio_en_curso: null } }))
    await page.route(`**/api/v1/predios/${uuid}`, (r) =>
      r.fulfill({
        json: {
          uuid,
          al_corriente: true,
          estado: 'activo',
          exento,
          saldo_predial: '0.00',
          superficie_m2: '64.00',
          tipo_predio: 'urbano',
          tipo_registro: exento ? 'ejido' : 'privado',
          uso: 'habitacional',
          valor_autorizado: false,
        },
      }),
    )

    await page.goto('/recibos')
    await expect(page.getByText(mensaje, { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Continuar al pago' })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Continuar con el pago' })).toHaveCount(0)
  })
}

test('RF-VAL-01 · el Director ve el impacto y aprueba', async ({ page }) => {
  await sesion(page, 'DIR', ['valor:autorizar:todos'])
  let decision: unknown
  await page.route('**/api/v1/valores/propuestas**', (r) => {
    const p = { id: 5, tipo: 'suelo', descripcion: 'Suelo en la colonia Centro: $250.00 por m²', motivo: 'Estudio', desde: '2027-01-01', afectados: 1234, estado: 'por_autorizar', motivo_decision: null, mia: false, propuesta_en: '2026-12-01T09:00:00Z' }
    if (r.request().method() === 'POST') {
      decision = r.request().postDataJSON()
      return r.fulfill({ json: { ...p, estado: 'aprobada' } })
    }
    return r.fulfill({ json: [p] })
  })
  await page.goto('/personal/valores')
  await expect(page.getByText('1,234')).toBeVisible()
  await page.getByRole('button', { name: 'Aprobar' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Aprobar' }).click()
  await expect(page.getByText('Decisión guardada')).toBeVisible()
  expect(decision).toEqual({ decision: 'aprueba', motivo: null })
})

test('#490 · el Director ve en el mapa la manzana propuesta antes de decidir', async ({ page }) => {
  await sesion(page, 'DIR', ['valor:autorizar:todos'])
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  const anillo = [[-94.5582, 18.1547], [-94.5581, 18.1556], [-94.5587, 18.155], [-94.5583, 18.1548]]
  await page.route('**/api/v1/valores/propuestas**', (r) => r.fulfill({
    json: [{
      id: 1, tipo: 'manzana', descripcion: 'Manzana 026 en Región 02-12 · orden 1', motivo: 'Manzana indicada en el croquis', desde: '2026-12-10',
      afectados: 0, estado: 'por_autorizar', motivo_decision: null, mia: false, propuesta_en: '2026-12-10T12:00:00Z',
      poligono: anillo, lote: anillo.slice(0, 3), region_id: 138,
    }],
  }))
  await page.goto('/personal/valores')
  await page.getByRole('button', { name: 'Ver en el mapa' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Manzana 026 en Región 02-12 · orden 1' })
  await expect(dialogo.getByRole('img', { name: /Mapa de la manzana propuesta/ })).toBeVisible()
  await expect(dialogo.getByText('Límite de la región')).toBeVisible()
  await expect(dialogo.getByText('Lote de la orden')).toBeVisible()
})

test('RF-TRA-11 · el Gestor captura la cédula y ve el avalúo', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'cedula:editar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  let guardado: { uso?: string; coeficientes?: number[] } = {}
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => {
    const datos = { uso: 'indefinido', estado_fisico: null, tipo_suelo: null, coeficientes: [], construcciones: [] }
    const base = {
      capturada: false,
      editable: true,
      enviable: false,
      tipo_predio: 'urbano',
      datos,
      avaluo: { terreno: '1000.00', construcciones: '0.00', total: '1000.00', provisional: false },
      coeficientes: [{ id: 1, nombre: 'esquina: comercial', factor: 1.15 }],
      tipologias: [],
      conservaciones: [{ clave: 'bueno', nombre: 'Bueno' }],
      terminaciones: [{ clave: 'terminada', nombre: 'Terminada' }],
    }
    if (r.request().method() !== 'PUT') return r.fulfill({ json: base })
    guardado = r.request().postDataJSON()
    return r.fulfill({ json: { ...base, capturada: true, datos: guardado, avaluo: { ...base.avaluo, total: '1150.00' } } })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByLabel('Destino').click()
  await page.getByRole('option', { name: 'Comercial' }).click()
  await page.getByLabel(/esquina: comercial/).check()
  await page.getByRole('button', { name: 'Guardar captura' }).click()
  await expect(page.getByText('$1,150.00')).toBeVisible()
  expect(guardado).toMatchObject({ uso: 'comercial', coeficientes: [1] })
})

const capturaConConstruccion = (editable: boolean) => ({
  capturada: true,
  editable,
  enviable: false,
  tipo_predio: 'urbano',
  datos: {
    uso: 'habitacional',
    estado_fisico: 'construido',
    tipo_suelo: null,
    coeficientes: [5],
    construcciones: [{ id: 1, tipologia_id: 3, estado: 'bueno', terminacion: 'obra_negra', anio: 1992, area_m2: 307.57, niveles: 2 }],
  },
  avaluo: { terreno: '271950.00', construcciones: '1291794.00', total: '1563744.00', provisional: false },
  coeficientes: [{ id: 5, nombre: 'Topografía: pendiente fuerte', factor: 0.85 }],
  tipologias: [{ id: 3, nombre: 'Habitacional popular', valor_m2: '4200.00' }],
  conservaciones: [
    { clave: 'bueno', nombre: 'Bueno' },
    { clave: 'regular', nombre: 'Regular' },
    { clave: 'malo', nombre: 'Malo' },
  ],
  terminaciones: [
    { clave: 'terminada', nombre: 'Terminada' },
    { clave: 'obra_negra', nombre: 'Obra negra' },
  ],
})

// Corre en los proyectos escritorio y teléfono de playwright.config.ts.
test('RF-TRA-11 · la captura se lee con nombres y sin encimarse', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'cedula:editar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: capturaConConstruccion(true) }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.locator('#tip-0')).toHaveText('Habitacional popular')
  await expect(page.locator('#est-0')).toHaveText('Bueno')
  await expect(page.locator('#ter-0')).toHaveText('Obra negra')
  await expect(page.getByLabel(/Topografía: pendiente fuerte/)).toBeVisible()
  await expect(page.getByText(/obra_negra|topografia/)).toHaveCount(0)
  await expect(page.getByText(/solo lectura/i)).toHaveCount(0)

  // Cada campo con su ancho: ninguno se encima con otro y ningún texto se corta.
  const campos = ['tip-0', 'est-0', 'ter-0', 'anio-0', 'area-0', 'niv-0']
  const cajas = await Promise.all(campos.map(async (id) => ({ id, c: (await page.locator(`#${id}`).boundingBox())! })))
  const encimados = cajas.flatMap((a, i) =>
    cajas.slice(i + 1).filter((b) => a.c.x < b.c.x + b.c.width && b.c.x < a.c.x + a.c.width && a.c.y < b.c.y + b.c.height && b.c.y < a.c.y + a.c.height).map((b) => `${a.id}/${b.id}`),
  )
  expect(encimados).toEqual([])
  const cortados = await page.evaluate(
    (ids) =>
      ids.filter((id) => {
        const v = document.querySelector(`#${id} [data-slot=select-value]`)
        return v !== null && v.scrollWidth > v.clientWidth
      }),
    campos,
  )
  expect(cortados).toEqual([])
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)

  await page.locator('#ter-0').click()
  await page.getByRole('option', { name: 'Terminada' }).click()
  const guardar = page.getByRole('button', { name: 'Guardar captura' })
  const formulario = page.locator('form').filter({ has: guardar })
  await formulario.evaluate((elemento) => elemento.addEventListener('submit', () => elemento.setAttribute('data-envio', 'si')))
  const area = page.locator('#area-0')
  await area.fill('302')
  await area.press('Enter')
  await expect(formulario).not.toHaveAttribute('data-envio', 'si')

  await sinBrincos(page, { tipologia: page.locator('#tip-0'), terminacion: page.locator('#ter-0'), guardar }, async () => {
    await guardar.press('Space')
    await expect(page.getByText('Captura guardada')).toBeVisible()
  })
})

test('RF-TRA-11 · los números de la captura no aceptan letras ni signos y no se guardan vacíos', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'cedula:editar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  const envios: { construcciones: object[] }[] = []
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => {
    if (r.request().method() !== 'GET') envios.push(r.request().postDataJSON())
    return r.fulfill({ json: capturaConConstruccion(true) })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const [anio, area, niveles] = [page.locator('#anio-0'), page.locator('#area-0'), page.locator('#niv-0')]
  const guardar = page.getByRole('button', { name: 'Guardar captura' })
  await expect(area.locator('..').getByText('m²', { exact: true })).toBeVisible()
  await expect(area).toHaveValue('307.57')

  await area.fill('')
  await area.pressSequentially('-1e2m0,5')
  await expect(area).toHaveValue('120,5')
  await niveles.fill('')
  await niveles.pressSequentially('-e')
  await expect(niveles).toHaveValue('')
  await anio.fill('1500')

  // El vacío se queda vacío (antes pasaba a 0), dice qué falta y no se manda; el foco va al primero.
  await guardar.click()
  await expect(anio).toBeFocused()
  await expect(anio).toHaveAttribute('aria-invalid', 'true')
  await expect(page.locator('#anio-0-error')).toContainText('Escribe un año de 1800 a')
  await expect(page.locator('#niv-0-error')).toHaveText('Escribe de 1 a 100 niveles')
  await expect(page.locator('#area-0-error')).toBeEmpty()
  expect(envios).toHaveLength(0)

  await anio.fill('1992')
  await niveles.fill('3')
  await guardar.click()
  await expect(page.getByText('Captura guardada')).toBeVisible()
  expect(envios).toHaveLength(1)
  expect(envios[0]!.construcciones[0]).toMatchObject({ anio: 1992, area_m2: 120.5, niveles: 3 })
})

test('RF-TRA-11 · la captura de la cédula emitida dice que es solo lectura', async ({ page }) => {
  await sesion(page, 'DIR', ['tramite:ver:todos', 'cedula:firmar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('emitido') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: capturaConConstruccion(false) }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('status').filter({ hasText: 'Cédula emitida: solo lectura' })).toBeVisible()
  await expect(page.locator('#tip-0')).toHaveText('Habitacional popular')
  await expect(page.locator('#est-0')).toHaveText('Bueno')
  await expect(page.locator('#ter-0')).toBeDisabled()
  await expect(page.locator('#ter-0')).toHaveText('Obra negra')
  await expect(page.getByRole('button', { name: 'Guardar captura' })).toHaveCount(0)
})

test('KAT-20: la captura muestra completo un nombre largo de la API', async ({ page }) => {
  const captura = capturaConConstruccion(false)
  const nombre = 'Habitacional popular con ampliaciones de estructura y acabados parciales'
  captura.tipologias[0]!.nombre = nombre
  await sesion(page, 'DIR', ['tramite:ver:todos', 'cedula:firmar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('emitido') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: captura }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const tipologia = page.locator('#tip-0')
  await expect(tipologia).toHaveText(nombre)
  await expect(tipologia).toBeDisabled()
  const valor = tipologia.locator('[data-slot=select-value]')
  await expect(valor).toHaveCSS('-webkit-line-clamp', 'none')
  expect(await valor.evaluate((elemento) =>
    elemento.scrollHeight <= elemento.clientHeight && elemento.scrollWidth <= elemento.clientWidth,
  )).toBe(true)
})

test('RF-CAS-06 · el Director reasigna el caso a otro Gestor con motivo', async ({ page }) => {
  await sesion(page, 'DIR', ['tramite:ver:todos', 'caso:reasignar:todos'])
  const motivo = 'Iván está de vacaciones'
  let asignado = 'Iván Gestor'
  const casoActual = () => ({
    ...caso,
    asignado,
    movimientos: asignado === 'Gema Gestora'
      ? [{ tipo: 'reasignar', de: 'Iván Gestor', a: asignado, por: 'Dora Directora', motivo, creado_en: '2026-12-07T16:00:00Z' }]
      : [],
  })
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: { ...tramite('en_revision', 'no_adeudo'), asignado, gestor: asignado } }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: casoActual() }))
  await page.route('**/api/v1/casos/gestores**', (r) => {
    expect(new URL(r.request().url()).searchParams.get('folio')).toBe(FOLIO)
    const gestores = [{ id: 7, nombre: 'Gema Gestora', abiertos: 1, recibidos_mes: 5 }, { id: 8, nombre: 'Iván Gestor', abiertos: 4 }]
    return r.fulfill({ json: gestores.filter((g) => g.nombre !== asignado) })
  })
  let cuerpo: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso/reasignar`, (r) => {
    cuerpo = r.request().postDataJSON()
    asignado = 'Gema Gestora'
    return r.fulfill({ json: casoActual() })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Gestor asignado: Iván Gestor.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Reasignar' })).toBeDisabled()
  await page.getByLabel('Gestor que lo recibe').click()
  await expect(page.getByRole('option', { name: /Iván Gestor/ })).toHaveCount(0)
  await page.getByRole('option', { name: /Gema Gestora · 1 caso abierto · 5 recibidos este mes/ }).click()
  await page.getByRole('button', { name: 'Reasignar' }).click()
  await page.getByLabel('Motivo').fill(motivo)
  await page.getByRole('dialog').getByRole('button', { name: 'Reasignar' }).click()
  await expect(page.getByText(/reasignado a Gema Gestora/)).toBeVisible()
  await expect(page.getByText('Gestor asignado: Gema Gestora.')).toBeVisible()
  await expect(page.getByText('Dora Directora lo reasignó de Iván Gestor a Gema Gestora.')).toBeVisible()
  await expect(page.getByText(`Motivo: ${motivo}`)).toBeVisible()
  expect(cuerpo).toEqual({ gestor: 7, motivo })
})

for (const [estado, permisos, descripcion] of [
  ['en_revision', ['tramite:ver:todos'], 'sin permiso para reasignar'],
  ['emitido', ['tramite:ver:todos', 'caso:reasignar:todos'], 'con el caso cerrado'],
] as const) {
  test(`RF-CAS-06 · el Director no tiene acción de reasignar ${descripcion}`, async ({ page }) => {
    await sesion(page, 'DIR', [...permisos])
    await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: { ...tramite(estado, 'no_adeudo'), asignado: 'Iván Gestor' } }))
    await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: { ...caso, asignado: 'Iván Gestor' } }))
    await page.goto(`/personal/bandeja/${FOLIO}`)
    await expect(page.getByRole('heading', { name: 'Expediente', exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Reasignar caso' })).toHaveCount(0)
  })
}

test('BPMN G7 · el Gestor envía a firma la cédula pagada ya capturada', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'cedula:editar:todos'])
  let estado = 'pagado'
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite(estado) }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: caso }))
  let captura = capturaConConstruccion(true)
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => {
    if (r.request().method() === 'PUT') captura = { ...captura, datos: r.request().postDataJSON(), enviable: true }
    return r.fulfill({ json: { ...captura, editable: estado === 'pagado', enviable: estado === 'pagado' && captura.enviable } })
  })
  let enviada = false
  await page.route(`**/api/v1/tramites/${FOLIO}/enviar-a-firma`, (r) => {
    enviada = true
    estado = 'por_autorizar'
    return r.fulfill({ json: tramite(estado) })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const enviar = page.getByRole('button', { name: 'Enviar a firma' })
  const guardar = page.getByRole('button', { name: 'Guardar captura' })
  await expect(guardar).toBeVisible()
  await expect(enviar).toHaveCount(0)
  await page.getByLabel('Destino').click()
  await page.getByRole('option', { name: 'Comercial' }).click()
  await guardar.click()
  await expect(enviar).toBeEnabled()
  await page.getByLabel('Destino').click()
  await page.getByRole('option', { name: 'Habitacional' }).click()
  await expect(enviar).toBeDisabled()
  await expect(page.getByText('Guarda la captura antes de enviarla a firma.')).toBeVisible()
  expect(enviada).toBe(false)
  await guardar.click()
  await expect(enviar).toBeEnabled()
  await enviar.click()
  await expect(page.getByText('Cédula enviada a firma')).toBeVisible()
  expect(enviada).toBe(true)
  await expect(page.getByText('Por autorizar', { exact: true }).first()).toBeVisible()
  await expect(enviar).toHaveCount(0)
})

test('BPMN D2 · el Director devuelve la cédula y el Gestor recupera la captura editable', async ({ page }) => {
  await sesion(page, 'DIR', ['tramite:ver:todos', 'cedula:firmar:todos'])
  const motivo = 'Corrige el uso del predio'
  let estado = 'por_autorizar'
  const detalle = () => ({ ...tramite(estado), gestor: 'Gema Gestora', devolucion: estado === 'pagado' ? motivo : null })
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: detalle() }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (r) => r.fulfill({ json: capturaConConstruccion(estado === 'pagado') }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({
    json: { ...caso, asignado: 'Gema Gestora', mio: estado === 'pagado', devolucion: detalle().devolucion },
  }))
  let cuerpo: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/regresar`, (r) => {
    expect(r.request().method()).toBe('POST')
    cuerpo = r.request().postDataJSON()
    estado = 'pagado'
    return r.fulfill({ json: detalle() })
  })

  await page.goto(`/personal/bandeja/${FOLIO}`)
  await page.getByRole('button', { name: 'Devolver al Gestor' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo.getByRole('heading', { name: `Devolver al Gestor · ${FOLIO}` })).toBeVisible()
  // Dice cuándo devolver y cuándo rechazar, y sugiere motivos de la captura.
  await expect(dialogo).toContainText('Devuélvela si el error se puede corregir. Si no tiene arreglo, usa «Rechazar trámite».')
  await dialogo.getByRole('button', { name: 'Falta capturar una construcción.' }).click()
  await expect(dialogo.getByLabel('Motivo')).toHaveValue('Falta capturar una construcción.')
  await dialogo.getByLabel('Motivo').fill(motivo)
  await dialogo.getByRole('button', { name: 'Devolver al Gestor' }).click()
  await expect(page.getByText(`${FOLIO} devuelto al Gestor`, { exact: true })).toBeVisible()
  await expect(page.getByText('Pagado', { exact: true }).first()).toBeVisible()
  expect(cuerpo).toEqual({ motivo })

  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos', 'cedula:editar:todos'])
  await page.reload()
  await expect(page.getByLabel('Destino')).toBeEnabled()
  await expect(page.getByRole('button', { name: 'Guardar captura' })).toBeVisible()
  await expect(page.getByText(`El Director lo devolvió: ${motivo}`)).toBeVisible()
})

test('RF-CAS-01 · el Gestor pide soltar su caso con motivo, lo sigue llevando y queda en el historial (#926)', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision') }))
  const tomo = { tipo: 'tomar', de: null, a: 'Gema Gestora', por: 'Gema Gestora', motivo: null, creado_en: '2026-12-07T15:00:00Z' }
  const motivo = 'Me toca ventanilla\nRegreso por la tarde'
  let cuerpo: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso**`, (r) => {
    if (!r.request().url().endsWith('/soltar')) return r.fulfill({ json: { ...caso, asignado: 'Gema Gestora', mio: true, movimientos: [tomo] } })
    cuerpo = r.request().postDataJSON()
    const pidio = { tipo: 'pedir_soltar', de: 'Gema Gestora', a: null, por: 'Gema Gestora', motivo, creado_en: '2026-12-07T16:00:00Z' }
    return r.fulfill({ json: { ...caso, asignado: 'Gema Gestora', mio: true, movimientos: [tomo, pidio],
      soltar_pedido: { gestor: 'Gema Gestora', motivo, pedido_en: '2026-12-07T16:00:00Z' } } })
  })
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Gema Gestora tomó el caso.')).toBeVisible()
  await page.getByRole('button', { name: 'Pedir soltar el caso' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo).toContainText('Mientras tanto lo sigues llevando.')
  const confirmar = dialogo.getByRole('button', { name: 'Enviar solicitud' })
  await confirmar.click()
  await expect(dialogo.getByText('Explícalo con al menos 2 palabras y 10 caracteres')).toBeVisible()
  expect(cuerpo).toBeUndefined()
  const campo = dialogo.getByLabel('Motivo')
  await campo.fill('Me toca ventanilla')
  await campo.press('Enter')
  await expect(campo).toHaveValue('Me toca ventanilla\n')
  await expect(dialogo).toBeVisible()
  expect(cuerpo).toBeUndefined()
  await campo.pressSequentially('Regreso por la tarde')
  await confirmar.press('Enter')
  await expect(page.getByText('Lo llevas tú.')).toBeVisible()
  await expect(page.getByText('Lo sigues llevando hasta que el Director decida.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Pedir soltar el caso' })).toHaveCount(0)
  await expect(page.getByText('Gema Gestora pidió soltar el caso.')).toBeVisible()
  await expect(page.getByText('Motivo: Me toca ventanilla Regreso por la tarde')).toBeVisible()
  expect(cuerpo).toEqual({ motivo })
})

test('RF-CAS-06 · el Director aprueba que un Gestor suelte su caso y lo da a otro, o lo rechaza con motivo (#926)', async ({ page }) => {
  await sesion(page, 'DIR', ['tramite:ver:todos', 'caso:reasignar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: tramite('en_revision') }))
  const pedido = { gestor: 'Gema Gestora', motivo: 'Tengo demasiados casos esta semana', pedido_en: '2026-12-07T16:00:00Z' }
  let pendiente = true
  const cuerpos: unknown[] = []
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({
    json: { ...caso, asignado: pendiente ? 'Gema Gestora' : 'Hugo Gestor', mio: false, soltar_pedido: pendiente ? pedido : null },
  }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso/soltar/decision`, (r) => {
    cuerpos.push(r.request().postDataJSON())
    pendiente = false
    return r.fulfill({ json: { ...caso, asignado: 'Hugo Gestor', mio: false, soltar_pedido: null } })
  })
  await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [{ id: 8, nombre: 'Hugo Gestor', abiertos: 2, recibidos_mes: 4 }] }))
  await page.route('**/api/v1/casos/solicitudes-soltar', (r) => r.fulfill({ json: [] }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const panel = page.locator('section', { has: page.getByRole('heading', { name: 'Solicitud para soltar el caso' }) })
  await expect(panel).toContainText('Gema Gestora pidió soltarlo')
  await expect(panel).toContainText('Tengo demasiados casos esta semana')

  // Rechazar pide motivo; aprobar sin elegir deja que el sistema elija.
  await panel.getByRole('button', { name: 'Rechazar' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByRole('button', { name: 'Rechazar' }).click()
  await expect(dialogo.getByText('Explícalo con al menos 2 palabras y 10 caracteres')).toBeVisible()
  expect(cuerpos).toEqual([])
  await page.keyboard.press('Escape')
  await panel.getByRole('button', { name: 'Aprobar' }).click()
  await expect(page.getByText(`${FOLIO} pasó a Hugo Gestor`)).toBeVisible()
  expect(cuerpos).toEqual([{ aprobar: true, gestor: null }])
  await expect(page.getByRole('heading', { name: 'Solicitud para soltar el caso' })).toHaveCount(0)
})

test('#927 · la bandeja va por prioridad, dice cuánto lleva cada caso y se puede ordenar por recientes', async ({ page }) => {
  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos'])
  const consultas: string[] = []
  await page.route((u) => u.pathname === '/api/v1/tramites', (r) => {
    consultas.push(new URL(r.request().url()).search)
    return r.fulfill({
      json: {
        elementos: [
          { ...tramite('en_revision'), folio: 'CAT-2026-000927', dias_habiles: 1, dias_transcurridos: 14, prioridad: 'urgente', mio: true },
          { ...tramite('en_revision'), folio: 'CAT-2026-000928', dias_habiles: 14, dias_transcurridos: 1, documento_esperando: 3, prioridad: 'alta', mio: true },
          { ...tramite('en_revision'), folio: 'CAT-2026-000929', dias_habiles: 15, dias_transcurridos: 0, prioridad: 'normal', mio: true },
        ],
        total: 3,
      },
    })
  })
  await page.goto('/personal/bandeja')
  const fila = (folio: string) => page.getByRole('row', { name: new RegExp(folio.slice(-6)) })
  await expect(fila('CAT-2026-000927')).toContainText('Urgente')
  await expect(fila('CAT-2026-000927')).toContainText('lleva 14 días hábiles')
  await expect(fila('CAT-2026-000928')).toContainText('Alta')
  await expect(fila('CAT-2026-000928')).toContainText('Documento esperando revisión desde hace 3 días hábiles')
  await expect(fila('CAT-2026-000929')).toContainText('llegó hoy')
  await expect(fila('CAT-2026-000929')).not.toContainText('Normal')
  expect(consultas.at(-1)).not.toContain('orden=')
  await page.getByLabel('Ordenar por').click()
  await page.getByRole('option', { name: 'Más recientes' }).click()
  await expect.poll(() => consultas.at(-1)).toContain('orden=recientes')
})

test('RF-CAS-01 · la bandeja dice quién lleva cada caso y los días hábiles que le quedan', async ({ page }) => {
  await sesion(page, 'DIR', ['tramite:ver:todos', 'cedula:firmar:todos'])
  const fila = (folio: string, asignado: string | null, dias_habiles: number | null, estado = 'en_revision') => ({
    ...tramite(estado),
    folio,
    asignado,
    dias_habiles,
  })
  let consulta = ''
  await page.route((u) => u.pathname === '/api/v1/tramites', (r) => {
    consulta = new URL(r.request().url()).search
    return r.fulfill({
      json: {
        elementos: [
          fila('CAT-2026-000901', 'Gema Gestora', 8),
          fila('CAT-2026-000902', null, 0),
          fila('CAT-2026-000903', 'Iván Gestor', -2),
          fila('CAT-2026-000904', 'Iván Gestor', null, 'emitido'),
          fila('CAT-2026-000905', 'Gema Gestora', 3),
          fila('CAT-2026-000906', 'Gema Gestora', 4),
        ],
        total: 6,
      },
    })
  })
  await page.goto('/personal')
  await page.getByRole('link', { name: 'Firma de cédulas' }).click()
  await expect(page.getByRole('columnheader', { name: 'Lo lleva' })).toBeVisible()
  if (test.info().project.name === 'telefono') {
    await page.setViewportSize({ width: 375, height: 800 })
    const tabla = page.getByRole('table', { name: 'Bandeja de trámites' })
    await expect(tabla.getByRole('row', { name: /000901/ }).getByText('Lo lleva', { exact: true })).toBeVisible()
    const contenedor = page.getByRole('region', { name: 'Bandeja de trámites', exact: true })
    expect(await contenedor.evaluate((nodo) => nodo.scrollWidth <= nodo.clientWidth)).toBe(true)
  }
  expect(consulta).toContain('estado=por_autorizar')
  expect(consulta).toContain('tipo=cedula')
  await expect(page.getByRole('row', { name: /000901/ })).toContainText('Gema Gestora')
  await expect(page.getByRole('row', { name: /000901/ })).toContainText('Quedan 8 días hábiles')
  await expect(page.getByRole('row', { name: /000902/ })).toContainText('Sin asignar')
  await expect(page.getByRole('row', { name: /000902/ })).toContainText('Vence hoy')
  await expect(page.getByRole('row', { name: /000903/ })).toContainText('Venció hace 2 días hábiles')
  await expect(page.getByRole('row', { name: /000904/ })).not.toContainText('hábil')
  await expect(page.getByText('Quedan 3 días hábiles')).toHaveClass(/\btext-destructive\b/)
  await expect(page.getByText('Quedan 4 días hábiles')).not.toHaveClass(/\btext-destructive\b/)
})

test('KAT-11: el expediente del personal se recupera de un error de carga', async ({ page }, info) => {
  await page.setViewportSize({ width: info.project.name === 'telefono' ? 360 : 1280, height: 800 })
  await sesion(page, 'DIR', ['tramite:ver:todos', 'cedula:firmar:todos'])
  let recuperado = false
  await page.route(`**/api/v1/tramites/${FOLIO}`, (peticion) => recuperado
    ? peticion.fulfill({ json: tramite('en_revision') })
    : peticion.fulfill({
      status: 500,
      contentType: 'application/problem+json',
      json: { type: 'error-prueba', title: 'Error al consultar el expediente', status: 500 },
    }))
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (peticion) => peticion.fulfill({ json: caso }))
  await page.route(`**/api/v1/tramites/${FOLIO}/captura`, (peticion) => peticion.fulfill({ json: capturaConConstruccion(false) }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByRole('alert').filter({ hasText: 'Error al consultar el expediente' })).toBeVisible()
  recuperado = true
  await page.getByRole('button', { name: 'Reintentar', exact: true }).click()
  // #685: con el expediente aprobado, la ficha abre en la pestaña de la captura; el expediente queda a un clic.
  await expect(page.getByRole('tab', { name: 'Expediente', exact: true })).toBeVisible()
  await expect(page.getByText('Expediente pendiente de revisión.', { exact: false })).toBeVisible()
  if (info.project.name === 'escritorio') {
    await page.getByRole('tab', { name: 'Captura de la cédula' }).click()
    const anchoPanel = async (titulo: string) => (await page.getByRole('heading', { name: titulo, exact: true }).locator('..').boundingBox())!.width
    // #861: la captura va en la columna ancha, junto al historial; los datos de la solicitud, en la angosta.
    expect(await anchoPanel('Cédula')).toBeGreaterThan(await anchoPanel('Datos de la solicitud'))
    expect(await anchoPanel('Cédula')).toBe(await anchoPanel('Historial'))
  }
})

test('#774 · en el alta, quien la pidió y el Gestor ven lo que se declaró', async ({ page }) => {
  const alta = {
    colonia: 'Centro',
    domicilio: 'Hidalgo 12 int. B',
    calle: 'Hidalgo',
    entre_calles: ['Juárez', 'Morelos'],
    tipo_predio: 'urbano',
    superficie_m2: '1250.50',
    terreno: 'casa_1',
    con_punto: true,
  }
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios'] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: { ...tramite('pagado', 'alta'), alta } }))
  await page.goto(`/mis-tramites/${FOLIO}`)
  const panel = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Lo que declaraste' }) })
  for (const texto of ['Centro', 'Hidalgo 12 int. B', 'Juárez y Morelos', 'Urbano', '1,250.50 m²', 'Casa de 1 piso', 'Marcada']) {
    await expect(panel.getByText(texto, { exact: true })).toBeVisible()
  }
  await page.unroute('**/api/v1/sesiones/actual')
  await sesion(page, 'GES', ['tramite:ver:todos', 'documento:revisar:todos'])
  await page.route(`**/api/v1/tramites/${FOLIO}/caso**`, (r) => r.fulfill({ json: caso }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  const delPersonal = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Lo que declaró el solicitante' }) })
  await expect(delPersonal.getByText('Hidalgo 12 int. B')).toBeVisible()
})
