import { expect, test, type Page } from '@playwright/test'

// #687, #913 · RF-CTA-13: la validación de identidad es un estado de la cuenta, no un trámite. Mientras falta, el inicio
// y «Mis trámites» muestran los pasos en orden; «Mi identidad» está en el menú y tiene «Regresar». API simulada.

const ciudadano = {
  rol: 'CIU',
  nombre: 'Demo Ciudadano',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const enRevision = {
  probada: false,
  tipo_persona: 'fisica',
  estado: 'por_revisar',
  motivo: null,
  documentos: [{ clave: 'INE', nombre: 'Identificación oficial', subido_en: '2026-12-10T10:00:00Z' }],
}
const tramite = (n: number) => ({
  asignado: null,
  clave: '3003900101001001000000',
  direccion: 'Calle Prueba 12',
  devolucion: null,
  mio: null,
  dias_habiles: 10,
  estado: 'en_revision',
  fecha_limite: '2026-12-30',
  fecha_solicitud: '2026-12-09T10:00:00Z',
  folio: `CAT-2026-00012${n}`,
  predio_uuid: null,
  tipo: 'cedula',
  titular: 'DEMO CIU',
})

async function simular(page: Page, sesion: object = ciudadano, identidad: object = enRevision) {
  const pedidas: string[] = []
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/cuentas/identidad', (r) => {
    pedidas.push(r.request().url())
    return r.fulfill({ json: identidad })
  })
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const pagina = Number(new URL(r.request().url()).searchParams.get('pagina'))
    return r.fulfill({ json: { elementos: pagina === 1 ? [1, 2, 3].map(tramite) : [], total: 3 } })
  })
  return pedidas
}

test('#913 · «Mis trámites» muestra los pasos con la identidad en revisión y lleva a «Mi identidad», que tiene «Regresar»', async ({ page }) => {
  await simular(page)
  await page.goto('/mis-tramites')
  const pasos = page.getByRole('region', { name: 'Para empezar, sigue estos pasos' })
  await expect(pasos.locator('[aria-current="step"]')).toContainText('Un Gestor los revisa y te avisamos por correo')
  await expect(page.getByRole('table', { name: 'Mis trámites' })).toHaveCount(0)
  await pasos.getByRole('link', { name: 'Ver Mi identidad' }).click()
  await expect(page.getByRole('heading', { name: 'Mi identidad' })).toBeVisible()
  // Ya enviada, la página no vuelve a pedir que valide.
  await expect(page.getByText('Los revisa un Gestor y te avisamos por correo cuando termine.')).toBeVisible()
  await expect(page.getByText('valida tu identidad aquí')).toHaveCount(0)
  await page.getByRole('link', { name: 'Regresar' }).click()
  await expect(page).toHaveURL(/\/mis-tramites/)
})

test('#687 · «Mi identidad» está en el menú y, abierta directo, regresa a «Mis predios»', async ({ page }) => {
  await simular(page)
  await page.goto('/mis-tramites')
  await page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Mi identidad' }).click()
  await expect(page).toHaveURL(/\/identidad$/)
  await page.goto('/identidad')
  await expect(page.getByRole('link', { name: 'Mis predios' }).first()).toHaveAttribute('href', '/mis-predios')
})

test('#913 · el inicio muestra los pasos a la cuenta que aún no confirma su identidad', async ({ page }) => {
  await simular(page, ciudadano, { ...enRevision, estado: 'observada' })
  await page.goto('/')
  const pasos = page.getByRole('region', { name: 'Para empezar, sigue estos pasos' })
  await expect(pasos.locator('[aria-current="step"]')).toContainText('corregir un documento')
  await expect(pasos.getByRole('link', { name: 'Corregir mis documentos' })).toHaveAttribute('href', '/identidad')
})

test('#687 · el personal no ve «Mi identidad» ni pide el estado de identidad', async ({ page }) => {
  const pedidas = await simular(page, { rol: 'GES', nombre: 'Demo GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos'] })
  await page.goto('/')
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Ir al backoffice' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mi identidad' })).toHaveCount(0)
  expect(pedidas).toEqual([])
})

test('#687 · una página fuera de rango en «Mis trámites» lleva a la última válida', async ({ page }) => {
  await simular(page, ciudadano, { ...enRevision, probada: true, estado: 'validada' })
  await page.goto('/mis-tramites?pagina=99999')
  await expect(page).toHaveURL(/pagina=1$/)
  await expect(page.getByText('CAT-2026-000121')).toBeVisible()
  await expect(page.getByText('Página 1 de 1')).toBeVisible()
  await expect(page.getByText('Aún no has solicitado trámites.')).toHaveCount(0)
})
