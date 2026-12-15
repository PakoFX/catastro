import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

import { opciones } from '../src/lib/asistente'
import { servicioDelPredio } from '../src/lib/fichas-servicios'
import { datosCuenta, datosMoral } from './datos-cuenta'

/** #955: el asistente ya no está en la portada; se abre con «¿Te ayudo?». */
async function abrirAsistente(page: import('@playwright/test').Page) {
  await page.getByRole('button', { name: '¿Te ayudo?' }).click()
  const dialogo = page.getByRole('dialog', { name: 'Orientación de Catastro' })
  await expect(dialogo).toBeVisible()
  return dialogo
}

const caminos = opciones.flatMap((grupo) => 'opciones' in grupo
  ? grupo.opciones.map((fin) => ({ inicio: grupo.opcion, fin }))
  : [{ inicio: '', fin: grupo }])

test('El asistente cubre las seis fichas del predio', () => {
  const fichas = caminos.flatMap(({ fin }) => fin.tipo ? [fin.tipo] : [])
  expect(fichas.sort()).toEqual([...servicioDelPredio.options].sort())
})

test('Las preguntas de orientación solo aparecen al abrir Ayuda', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  // #955: la portada no muestra las preguntas del asistente.
  await expect(page.getByRole('heading', { name: 'Trámites en línea' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Orientación' })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: '¿Qué necesitas hacer?' })).toHaveCount(0)
})

for (const { inicio, fin } of caminos) {
  test(`#972 · Ayuda sin sesión · ${fin.opcion}`, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
    await page.goto('/')
    const zona = await abrirAsistente(page)
    if (inicio) await zona.getByRole('button', { name: inicio }).click()
    await zona.getByRole('button', { name: fin.opcion, exact: true }).click()
    if (fin.destino === 'otro') await expect(zona.locator('a[href^="tel:"]')).toBeVisible()
    if (fin.destino === 'otro' || fin.destino === 'verificar') {
      const ruta = fin.destino === 'otro' ? '/ayuda' : '/verificar'
      await expect(zona.locator('a[href^="/"]').first()).toHaveAttribute('href', ruta)
    } else {
      const registro = zona.getByRole('button', { name: 'Crear mi cuenta', exact: true })
      await registro.click()
      await expect(registro).toHaveAttribute('aria-expanded', 'true')
      await zona.getByRole('link', { name: /Persona física/ }).hover()
      await expect(zona.getByRole('link', { name: /Persona física/ })).toHaveAttribute('href', '/registro?tipo=fisica')
      await expect(zona.getByRole('link', { name: /Persona moral/ })).toHaveAttribute('href', '/registro?tipo=moral')
      // #955: sin cuenta, «Ya tengo cuenta» entra y regresa a la acción elegida.
      await expect(zona.getByRole('link', { name: 'Ya tengo cuenta' })).toHaveAttribute('href', /^\/ingreso\?volver=/)
      await registro.click()
      await expect(registro).toHaveAttribute('aria-expanded', 'false')
    }
    if (fin.tipo) {
      await zona.getByRole('link', { name: 'Ver requisitos' }).click()
      await expect(page).toHaveURL((url) => url.pathname === '/servicios/' + fin.tipo)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    } else {
      await zona.getByRole('button', { name: 'Empezar de nuevo' }).click()
      await expect(zona.getByRole('button', { name: inicio || fin.opcion, exact: true })).toBeVisible()
    }
  })
}

test('#972 · Ayuda se despliega sin bloquear la página y las opciones no se desplazan al pasar el ratón', async ({ page }, info) => {
  await page.setViewportSize({ width: info.project.name === 'telefono' ? 390 : 1280, height: 720 })
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  const boton = page.getByRole('button', { name: '¿Te ayudo?' })
  const panel = await abrirAsistente(page)
  await expect(boton).toHaveAttribute('aria-expanded', 'true')
  await expect(panel).not.toHaveAttribute('aria-modal', 'true')
  await expect(panel).toHaveCSS('scrollbar-gutter', 'stable')
  await expect(page.getByRole('link', { name: 'Iniciar sesión' })).toBeVisible()

  const opciones = panel.getByRole('button').filter({ hasNotText: /^Cerrar$/ })
  const primera = panel.getByRole('button', { name: 'Necesito un documento de mi predio' })
  const segunda = panel.getByRole('button', { name: 'Quiero pagar mi predial' })
  await expect(primera).toHaveCSS('transition-property', /color/)
  await expect(primera).not.toHaveCSS('transition-property', 'all')
  if (info.project.name === 'escritorio') {
    const antes = (await primera.boundingBox())!
    const siguiente = (await segunda.boundingBox())!
    await page.mouse.move(antes.x + 24, antes.y + antes.height / 2)
    await page.mouse.move(siguiente.x + 24, siguiente.y + siguiente.height / 2, { steps: 12 })
    expect(await primera.boundingBox()).toEqual(antes)
    expect(await segunda.boundingBox()).toEqual(siguiente)
    for (const opcion of await opciones.all()) await opcion.hover()
  }
  await segunda.click()
  await panel.getByRole('link', { name: 'Ya tengo cuenta' }).click()
  await expect(page).toHaveURL((u) => u.pathname === '/ingreso' && u.searchParams.get('volver') === '/recibos')
  await expect(panel).toHaveCount(0)
})

test('#972 · Escape devuelve el foco y el clic fuera cierra Ayuda', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  const boton = page.getByRole('button', { name: '¿Te ayudo?' })
  const panel = await abrirAsistente(page)
  await page.keyboard.press('Escape')
  await expect(panel).toHaveCount(0)
  await expect(boton).toBeFocused()
  await boton.press('Enter')
  await expect(panel).toBeVisible()
  await expect(panel.locator(':focus')).toHaveCount(1)
  await page.mouse.click(4, 4)
  await expect(panel).toHaveCount(0)
  await expect(boton).toHaveAttribute('aria-expanded', 'false')
})

for (const probada of [false, true]) {
  test('Orientación según identidad validada: ' + probada, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
      rol: 'CIU', nombre: 'Ana', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
    } }))
    await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
      probada, tipo_persona: 'fisica', estado: probada ? 'validada' : 'por_revisar', motivo: null, documentos: [], datos: datosCuenta,
    } }))
    await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
    await page.goto('/')
    await page.getByRole('button', { name: '¿Te ayudo?' }).press('Enter')
    const dialogo = page.getByRole('dialog')
    await expect(dialogo).toBeVisible()
    const axe = await new AxeBuilder({ page }).include('[role="dialog"]').analyze()
    expect(axe.violations).toEqual([])
    for (const { inicio, fin } of caminos) {
      if (inicio) await dialogo.getByRole('button', { name: inicio }).press('Enter')
      await dialogo.getByRole('button', { name: fin.opcion, exact: true }).press('Enter')
      // #956: sin un trámite en revisión no se ofrece hablar con un Gestor, aunque la identidad esté validada.
      if (fin.destino === 'otro') await expect(dialogo.locator('a[href^="tel:"]')).toBeVisible()
      // #955: cada respuesta abre la acción exacta, no la pestaña general.
      const rutas = {
        verificar: '/verificar',
        otro: '/ayuda',
        pago: '/recibos',
        seguimiento: '/mis-tramites\\?pagina=1',
        ficha: fin.tipo === 'recibos' ? '/recibos' : `/mis-predios/tramites\\?tipo=${fin.tipo}`,
        predio: `/mis-predios\\?accion=${fin.accion}`,
      }
      const ruta = probada || ['verificar', 'otro'].includes(fin.destino) ? rutas[fin.destino] : '/identidad'
      await expect(dialogo.locator('a[href^="/"]').first()).toHaveAttribute('href', new RegExp('^' + ruta + '$'))
      await dialogo.getByRole('button', { name: 'Regresar' }).press('Enter')
      if (inicio) await dialogo.getByRole('button', { name: 'Empezar de nuevo' }).press('Enter')
    }
  })
}

const tramiteDe = (folio: string, estado: string, tipo = 'cedula') => ({
  folio, tipo, estado, titular: 'EMPRESA', fecha_solicitud: '2026-12-09T15:00:00Z', fecha_limite: '2027-01-12',
})

async function comoEmpresa(page: import('@playwright/test').Page, tramites: object[]) {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'MOR', nombre: 'Empresa', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:instrumento'],
  } }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
    probada: true, tipo_persona: 'moral', estado: 'validada', motivo: null, documentos: [], datos: datosMoral,
  } }))
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: tramites, total: tramites.length } }))
  await page.route('**/api/v1/consultas**', (r) => r.fulfill({ json: [] }))
  await page.goto('/')
  const zona = await abrirAsistente(page)
  await zona.getByRole('button', { name: /Mi caso es otro/ }).click()
  return zona
}

test('#956 · sin trámite en revisión (solo uno recibido) no se ofrece hablar con un Gestor', async ({ page }) => {
  const zona = await comoEmpresa(page, [tramiteDe('CAT-2026-000101', 'recibido')])
  await expect(zona.locator('a[href^="tel:"]')).toBeVisible()
  await expect(zona.getByRole('link', { name: 'Hablar con un Gestor' })).toHaveCount(0)
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Hablar con un Gestor' })).toHaveCount(0)
})

test('#975 · el pago del predial por pagar no cuenta como trámite en revisión', async ({ page }) => {
  const zona = await comoEmpresa(page, [tramiteDe('CAT-2026-000104', 'por_pagar', 'predial')])
  await expect(zona.locator('a[href^="tel:"]')).toBeVisible()
  await expect(zona.getByRole('link', { name: 'Hablar con un Gestor' })).toHaveCount(0)
})

test('#956 · con un trámite en revisión, el asistente lleva a escribirle a su Gestor', async ({ page }) => {
  const zona = await comoEmpresa(page, [tramiteDe('CAT-2026-000101', 'recibido'), tramiteDe('CAT-2026-000102', 'en_revision')])
  await page.route('**/api/v1/tramites/CAT-2026-000102', (r) => r.fulfill({ json: {
    ...tramiteDe('CAT-2026-000102', 'en_revision'), clave: null, direccion: null, eventos: [], requisitos: [],
    cancelacion: { puede: false, hasta: null, motivo: null },
  } }))
  await zona.getByRole('link', { name: 'Hablar con un Gestor' }).click()
  await expect(page).toHaveURL('/mis-consultas?folio=CAT-2026-000102')
  await expect(page.getByText('Tu duda sobre CAT-2026-000102', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Tu duda')).toBeVisible()
})

test('#956 · con varios trámites en revisión, pregunta sobre cuál', async ({ page }) => {
  const zona = await comoEmpresa(page, [tramiteDe('CAT-2026-000102', 'en_revision'), tramiteDe('CAT-2026-000103', 'por_pagar')])
  await expect(zona.getByText('¿Sobre cuál trámite es tu duda?')).toBeVisible()
  await zona.getByRole('link', { name: /CAT-2026-000103/ }).click()
  await expect(page).toHaveURL('/mis-consultas?folio=CAT-2026-000103')
})

test('#955 · «¿Cómo va mi trámite?» abre el expediente cuando solo hay uno abierto', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'CIU', nombre: 'Ana', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
  } }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
    probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [], datos: datosCuenta,
  } }))
  await page.route('**/api/v1/tramites/mios?**', (r) => r.fulfill({ json: { elementos: [tramiteDe('CAT-2026-000101', 'en_revision')], total: 1 } }))
  await page.goto('/')
  const dialogo = await abrirAsistente(page)
  await dialogo.getByRole('button', { name: '¿Cómo va mi trámite?' }).click()
  await expect(dialogo.getByRole('link', { name: 'Ver mi trámite CAT-2026-000101' })).toHaveAttribute('href', '/mis-tramites/CAT-2026-000101')
})
