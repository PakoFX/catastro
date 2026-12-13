import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

import { opciones } from '../src/lib/asistente'
import { tipoServicio } from '../src/lib/fichas-servicios'
import { datosCuenta, datosMoral } from './datos-cuenta'

const caminos = opciones.flatMap((grupo) => 'opciones' in grupo
  ? grupo.opciones.map((fin) => ({ inicio: grupo.opcion, fin }))
  : [{ inicio: '', fin: grupo }])

test('Las seis fichas se abren en tres toques y cada salida pública tiene destino', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  await page.goto('/')
  const zona = page.getByRole('region', { name: 'Orientación' })
  test.setTimeout(90_000)
  const fichas = []
  for (const { inicio, fin } of caminos) {
    if (inicio) await zona.getByRole('button', { name: inicio }).click()
    await zona.getByRole('button', { name: fin.opcion, exact: true }).click()
    if (fin.destino === 'otro') await expect(zona.locator('a[href^="tel:"]')).toBeVisible()
    const ruta = fin.destino === 'otro' ? '/ayuda' : fin.destino === 'verificar' ? '/verificar' : '/registro'
    await expect(zona.locator('a[href^="/"]').first()).toHaveAttribute('href', ruta)
    if (fin.tipo) {
      fichas.push(fin.tipo)
      await zona.getByRole('link', { name: 'Ver requisitos' }).click()
      await expect(page).toHaveURL((url) => url.pathname === '/servicios/' + fin.tipo)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      await page.goto('/')
    } else {
      await zona.getByRole('button', { name: 'Empezar de nuevo' }).click()
    }
  }
  expect(fichas.sort()).toEqual([...tipoServicio.options].sort())
})

for (const probada of [false, true]) {
  test('Orientación según identidad validada: ' + probada, async ({ page }) => {
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
      rol: 'CIU', nombre: 'Ana', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
    } }))
    await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
      probada, tipo_persona: 'fisica', estado: probada ? 'validada' : 'por_revisar', motivo: null, documentos: [], datos: datosCuenta,
    } }))
    await page.goto('/')
    await page.getByRole('button', { name: '¿Te ayudo?' }).press('Enter')
    const dialogo = page.getByRole('dialog')
    await expect(dialogo).toBeVisible()
    const axe = await new AxeBuilder({ page }).include('[role="dialog"]').analyze()
    expect(axe.violations).toEqual([])
    for (const { inicio, fin } of caminos) {
      if (inicio) await dialogo.getByRole('button', { name: inicio }).press('Enter')
      await dialogo.getByRole('button', { name: fin.opcion, exact: true }).press('Enter')
      if (fin.destino === 'otro' && !probada) await expect(dialogo.locator('a[href^="tel:"]')).toBeVisible()
      const rutas = { verificar: '/verificar', otro: probada ? '/mis-consultas' : '/ayuda', pago: '/recibos', seguimiento: '/mis-tramites', ficha: fin.tipo === 'recibos' ? '/recibos' : '/mis-predios', predio: '/mis-predios' }
      const ruta = probada || ['verificar', 'otro'].includes(fin.destino) ? rutas[fin.destino] : '/identidad'
      await expect(dialogo.locator('a[href^="/"]').first()).toHaveAttribute('href', new RegExp('^' + ruta + '(\\?|$)'))
      await dialogo.getByRole('button', { name: 'Regresar' }).press('Enter')
      if (inicio) await dialogo.getByRole('button', { name: 'Empezar de nuevo' }).press('Enter')
    }
  })
}

test('#922 · una empresa validada llega desde el asistente a la consulta general', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: {
    rol: 'MOR', nombre: 'Empresa', elevada: false, segundo_factor: false, tiene_efirma: false, permisos: ['tramite:solicitar:instrumento'],
  } }))
  await page.route('**/api/v1/cuentas/identidad', (r) => r.fulfill({ json: {
    probada: true, tipo_persona: 'moral', estado: 'validada', motivo: null, documentos: [], datos: datosMoral,
  } }))
  await page.route('**/api/v1/consultas**', (r) => r.fulfill({ json: [] }))
  await page.goto('/')
  const zona = page.getByRole('region', { name: 'Orientación' })
  const enlace = zona.getByRole('link', { name: 'Hablar con un Gestor' })
  await expect(enlace).toHaveCount(0)
  await zona.getByRole('button', { name: /Mi caso es otro/ }).click()
  await enlace.click()
  await expect(page).toHaveURL('/mis-consultas')
  await expect(page.getByText('Nueva consulta general', { exact: true })).toBeVisible()
})
