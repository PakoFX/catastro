import { readFileSync } from 'node:fs'
import path from 'node:path'

import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// Vigencia de la INE en la revisión del Gestor (DIO-8, RF-DOC-03). API simulada, sin base.
const FOLIO = 'CAT-2026-000232'
const TRAMITE = `**/api/v1/tramites/${FOLIO}`
// Tarjeta inventada con tres QR, como el reverso de una credencial: el pequeño trae los números de prueba.
const FOTO = readFileSync(path.join(import.meta.dirname, 'archivos/ine-prueba.jpg'))
// Frente y reverso unidos como los sube el ciudadano; el frente es una tarjeta de prueba con la CURP y el nombre.
const FOTO_UNIDA = readFileSync(path.join(import.meta.dirname, 'archivos/ine-prueba-unida.jpg'))

const CURP = 'XAXA000101HVZXXX00'

const gestor = { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] }
const caso = {
  asignado: null, mio: false, motivo_cambio: null, porcentaje: null, transmite: null, clave_solicitada: null,
  causa_baja: null, falta_aceptar: false, visitas: [], tipos_documento: [],
}
const problema = (status: number, cuerpo: object) => ({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, ...cuerpo }) })

async function abrir(page: Page, { mime = 'image/jpeg', estado = 'en_revision_manual', consultas = [] as object[], sesion = gestor as object, foto = FOTO } = {}) {
  const hechas = [...consultas]
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route(TRAMITE, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO, tipo: 'cedula', estado: 'en_revision', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12',
        titular: 'DEMO CIU', clave: null, direccion: 'Benito Juárez 102', eventos: [],
        requisitos: [
          { clave: 'INE', nombre: 'Identificación oficial (INE)', obligatorio: true, condicion: null, documento: { id: 7, estado, mime, bytes: 1200, motivo_rechazo: null, subido_en: '2026-12-09T15:05:00Z' } },
        ],
      },
    }),
  )
  await page.route(`${TRAMITE}/caso`, (r) => r.fulfill({ json: caso }))
  await page.route(`${TRAMITE}/documentos/revisiones`, (r) => r.fulfill({ json: [] }))
  await page.route(`${TRAMITE}/documentos/7/archivo`, (r) => r.fulfill({ contentType: mime, body: foto }))
  await page.route(`${TRAMITE}/documentos/consultas-ine`, (r) => r.fulfill({ json: { simulado: true, consultas: hechas } }))
  await page.goto(`/personal/bandeja/${FOLIO}`)
  return hechas
}

/** El archivo de un envío multipart/form-data (el primero que trae nombre de archivo). */
function archivoDe(cuerpo: Buffer, tipoContenido: string) {
  const limite = /boundary=(.+)$/.exec(tipoContenido)?.[1]
  if (!limite) throw new Error(`sin boundary: ${tipoContenido}`)
  const separador = Buffer.from(`--${limite}`)
  let inicio = cuerpo.indexOf(separador)
  while (inicio >= 0) {
    const siguiente = cuerpo.indexOf(separador, inicio + separador.length)
    const parte = cuerpo.subarray(inicio + separador.length, siguiente < 0 ? cuerpo.length : siguiente)
    const fin = parte.indexOf('\r\n\r\n')
    const cabeceras = parte.subarray(0, fin).toString()
    if (fin >= 0 && /filename=/.test(cabeceras)) {
      return { tipo: /content-type:\s*([^\r\n]+)/i.exec(cabeceras)?.[1]?.trim(), datos: parte.subarray(fin + 4, parte.length - 2) }
    }
    inicio = siguiente
  }
  throw new Error('el envío no trae archivo')
}

const consulta = { documento_id: 7, resultado: 'vigente', simulada: true, consulto: 'DEMO GES', consultado_en: '2026-12-10T05:00:00Z', coincide_curp: true, coincide_nombre: true }

test('DIO-8 · RF-DOC-03 · lee el QR de la foto, consulta y deja la decisión al Gestor', async ({ page }) => {
  const hechas = await abrir(page)
  const ajenas: string[] = []
  page.on('request', (q) => /wasm/.test(q.url()) && !q.url().startsWith('http://localhost') && ajenas.push(q.url()))
  let enviado: unknown
  await page.route(`${TRAMITE}/documentos/7/consulta-ine`, (r) => {
    enviado = r.request().postDataJSON()
    hechas.unshift(consulta)
    return r.fulfill({ json: consulta })
  })
  const vigencia = page.getByRole('group', { name: 'Comprobación de la INE' })
  await expect(vigencia).toContainText('Sin consultar')
  const aprobar = page.getByRole('button', { name: 'Aprobar Identificación oficial (INE)' })

  await sinBrincos(page, { aprobar, vigencia }, async () => {
    await vigencia.getByRole('button', { name: 'Comprobar INE' }).click()
    const dialogo = page.getByRole('dialog')
    await expect(dialogo).toContainText('La vigencia la responde un simulador')
    await expect(dialogo.getByLabel('CIC')).toHaveValue('900000001')
    await expect(dialogo.getByLabel('Identificador del ciudadano')).toHaveValue('000000001')
    await expect(dialogo).toContainText('Números leídos del código QR')
    await dialogo.getByLabel('CURP del frente').fill(CURP)
    await dialogo.getByLabel('Nombre completo del frente').fill('Demo Ciu')
    expect((await new AxeBuilder({ page }).include('[role="dialog"]').analyze()).violations).toEqual([])
    await dialogo.getByRole('button', { name: 'Comprobar', exact: true }).click()
    await expect(dialogo).toHaveCount(0)
    await expect(vigencia).toContainText('La CURP y el nombre coinciden con la cuenta.')
    await expect(vigencia).toContainText('Vigencia de prueba (simulador) · DEMO GES')
  })
  expect(enviado).toEqual({ cic: '900000001', identificador_ciudadano: '000000001', curp: CURP, nombre: 'Demo Ciu' })
  expect(ajenas).toEqual([])
  await expect(vigencia.getByText('Vigente', { exact: true })).toBeVisible()
  await expect(aprobar).toBeEnabled()
})

test('DIO-8 · RF-DOC-03 · con el frente en la foto, la CURP y el nombre se leen solos', async ({ page }) => {
  test.setTimeout(120_000) // el OCR corre en el navegador y en CI tarda
  await abrir(page, { foto: FOTO_UNIDA })
  await page.getByRole('button', { name: 'Comprobar INE' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo.getByLabel('CIC')).toHaveValue('900000001')
  await expect(dialogo).toContainText('Leyendo la CURP y el nombre del frente')
  await expect(dialogo.getByLabel('CURP del frente')).toHaveValue(CURP, { timeout: 90_000 })
  await expect(dialogo.getByLabel('Nombre completo del frente')).toHaveValue('DEMO CIU')
  await expect(dialogo).toContainText('La lectura puede equivocarse')
})

test('DIO-8 · con un PDF se escriben a mano y los errores salen en su campo', async ({ page }) => {
  await abrir(page, { mime: 'application/pdf' })
  await page.route(`${TRAMITE}/documentos/7/consulta-ine`, (r) =>
    r.request().postDataJSON().cic === '900000004'
      ? r.fulfill(problema(503, { type: 'no-disponible', title: 'El servicio no está disponible, intenta en unos minutos' }))
      : r.fulfill(problema(422, { type: 'validacion-fallida', title: 'Hay datos por corregir', campos: { cic: 'El simulador solo acepta CIC de prueba' } })),
  )
  await page.getByRole('button', { name: 'Comprobar INE' }).click()
  const dialogo = page.getByRole('dialog')
  await expect(dialogo).toContainText('El código QR solo se lee de una foto')
  const consultar = dialogo.getByRole('button', { name: 'Comprobar', exact: true })
  await consultar.click()
  await expect(dialogo.getByText('Son 9 dígitos, sin espacios')).toHaveCount(2)
  await expect(dialogo.getByText('La CURP tiene 18 caracteres', { exact: false })).toBeVisible()
  await dialogo.getByLabel('CURP del frente').fill(CURP)
  await dialogo.getByLabel('Nombre completo del frente').fill('Demo Ciu')

  await dialogo.getByLabel('CIC').fill('123456789')
  await dialogo.getByLabel('Identificador del ciudadano').fill('000000001')
  await consultar.click()
  await expect(dialogo.getByText('El simulador solo acepta CIC de prueba')).toBeVisible()
  await dialogo.getByLabel('CIC').fill('900000004')
  await consultar.click()
  await expect(dialogo.getByText('El servicio no está disponible, intenta en unos minutos')).toBeVisible()
  await expect(dialogo.getByLabel('CIC')).toHaveValue('900000004')
})

test('DIO-8 · ya aprobada o para el Director, solo se ve el resultado', async ({ page }) => {
  await abrir(page, { estado: 'aprobado_manual', consultas: [{ ...consulta, coincide_curp: false }], sesion: { ...gestor, rol: 'DIR', permisos: ['tramite:ver:todos'] } })
  await expect(page.getByRole('group', { name: 'Comprobación de la INE' })).toContainText('La CURP no coincide con la cuenta.')
  await expect(page.getByRole('button', { name: 'Comprobar INE' })).toHaveCount(0)
})

test('DIO-8 · el ciudadano sube frente y reverso, y el QR se lee en la imagen unida', async ({ page }) => {
  await abrir(page, { sesion: { rol: 'CIU', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:propios', 'documento:subir:propios'] }, estado: 'rechazado' })
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route(TRAMITE, async (r) => {
    const base = { folio: FOLIO, tipo: 'cedula', estado: 'recibido', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12', titular: 'DEMO CIU', clave: null, direccion: null, eventos: [] }
    await r.fulfill({ json: { ...base, requisitos: [{ clave: 'INE', nombre: 'Identificación oficial (INE)', obligatorio: true, condicion: null, documento: null }] } })
  })
  const subidas: string[] = []
  let cuerpo = Buffer.alloc(0)
  await page.route(`${TRAMITE}/documentos`, (r) => {
    subidas.push(r.request().headers()['content-type'] ?? '')
    cuerpo = r.request().postDataBuffer() ?? cuerpo
    return r.fulfill(problema(409, { type: 'conflicto-estado', title: 'La operación no es posible en el estado actual', detail: 'Prueba: no se guarda' }))
  })
  await page.goto(`/mis-tramites/${FOLIO}`)
  await page.getByRole('button', { name: 'Subir Identificación oficial (INE)' }).click()
  const dialogo = page.getByRole('dialog')
  const subir = dialogo.getByRole('button', { name: 'Subir INE' })
  const foto = { name: 'lado.jpg', mimeType: 'image/jpeg', buffer: FOTO }
  await expect(subir).toBeDisabled()
  await sinBrincos(page, { subir }, async () => {
    await dialogo.getByLabel('Frente').setInputFiles(foto)
    await expect(dialogo.getByAltText('Frente elegido')).toBeVisible()
    await expect(subir).toBeDisabled() // con un solo lado no se puede
    await dialogo.getByLabel('Reverso').setInputFiles(foto)
    await expect(subir).toBeEnabled()
  })
  expect((await new AxeBuilder({ page }).include('[role="dialog"]').analyze()).violations).toEqual([])
  await subir.click()
  await expect(page.getByText('Prueba: no se guarda')).toBeVisible()
  expect(subidas).toHaveLength(1)
  await expect(dialogo).toBeVisible() // si falla, las fotos elegidas se conservan
  await expect(subir).toBeEnabled()

  // La imagen unida es la que sube el ciudadano y la que abre el Gestor: el QR del reverso se lee en ella.
  // (Se toma del envío, no de importar src/lib: el CI prueba el build, donde esos archivos no existen.)
  const unida = archivoDe(cuerpo, subidas[0])
  expect(unida.tipo).toBe('image/jpeg')
  await page.unrouteAll({ behavior: 'ignoreErrors' })
  await abrir(page, { foto: unida.datos })
  await page.getByRole('button', { name: 'Comprobar INE' }).click()
  await expect(page.getByRole('dialog').getByLabel('CIC')).toHaveValue('900000001')
  await expect(page.getByRole('dialog').getByLabel('Identificador del ciudadano')).toHaveValue('000000001')
})
