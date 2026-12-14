import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// Accesibilidad de las pantallas públicas (WCAG 2.1 AA con axe) en los dos temas: ingreso, registro y recuperación con
// sus errores de validación, verificador de documentos con un resultado vigente, Ayuda y las páginas legales.
// La portada está en accesibilidad-predios.spec.ts. API simulada (page.route), sin sesión.

const UUID = '01a1d405-582f-7a5c-aa4b-0cc1dec0070d'
const vigente = {
  resultado: 'vigente',
  tipo: 'recibo_oficial',
  folio: 'REC-2026-0000001',
  clave: '0104000010100100200006',
  emitido_en: '2026-11-13T21:39:03Z',
  vigente_hasta: null,
}

async function simularApi(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ status: 401, contentType: 'application/problem+json', json: { status: 401, title: 'No autenticado' } }),
  )
  await page.route('**/api/v1/verificar/*', (r) =>
    r.request().url().endsWith(UUID)
      ? r.fulfill({ json: vigente })
      : r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No encontrado' } }),
  )
}

/** Pone el tema antes de que cargue la app, como lo deja la barra de accesibilidad. */
const conTema = (page: Page, tema: 'claro' | 'oscuro') =>
  page.addInitScript((t) => localStorage.setItem('catastro.preferencias', JSON.stringify({ texto: 'normal', tema: t })), tema)

/** WCAG 2.1 A y AA. El lienzo del mapa (MapLibre) es una imagen: su texto alternativo lo da su región. */
async function revisar(page: Page) {
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).exclude('.maplibregl-canvas').analyze()
  const resumen = r.violations.map((v) => `${v.id}: ${v.help}\n  ${v.nodes.map((n) => n.target.join(' ')).join('\n  ')}`)
  expect(resumen, resumen.join('\n')).toEqual([])
}

/** Abre un formulario, lo envía vacío y espera a que aparezca su primer error de validación. */
async function conErrores(page: Page, ruta: string, titulo: string, boton: string) {
  await page.goto(ruta)
  await expect(page.getByRole('heading', { name: titulo, level: 1 })).toBeVisible({ timeout: 15_000 })
  await page.getByRole('button', { name: boton, exact: true }).click()
  await expect(page.locator('[aria-invalid="true"]').first()).toBeVisible()
}

for (const tema of ['claro', 'oscuro'] as const) {
  test(`Accesibilidad · Ingreso con errores de validación, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await conErrores(page, '/ingreso', 'Te damos la bienvenida', 'Iniciar sesión')
    await expect(page.getByText('Escribe tu contraseña')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Registro con errores de validación, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await conErrores(page, '/registro', 'Registro de Contribuyente', 'Completar Registro Catastral')
    await revisar(page)
  })

  test(`Accesibilidad · Registro de persona moral, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto('/registro')
    await page.getByRole('tab', { name: 'Persona Moral' }).click()
    await expect(page.getByRole('tabpanel', { name: 'Persona Moral' })).toBeVisible({ timeout: 15_000 })
    await revisar(page)
  })

  test(`Accesibilidad · Recuperar contraseña con errores de validación, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await conErrores(page, '/recuperar', 'Recupera tu contraseña', 'Enviar enlace')
    await revisar(page)
  })

  test(`Accesibilidad · Verificar documento con error de validación, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await conErrores(page, '/verificar', 'Verificar documento', 'Verificar')
    await revisar(page)
  })

  test(`Accesibilidad · Verificar documento con resultado vigente, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    await page.goto(`/v/${UUID}`)
    await expect(page.getByRole('heading', { name: 'Documento auténtico' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByText('REC-2026-0000001')).toBeVisible()
    await revisar(page)
  })

  test(`Accesibilidad · Ayuda con una pregunta abierta, tema ${tema}`, async ({ page }) => {
    await conTema(page, tema)
    await simularApi(page)
    // #636: los documentos de la respuesta salen del catálogo.
    await page.route('**/api/v1/tramites/requisitos?*', (r) =>
      r.fulfill({ json: [{ nombre: 'Instrumento público o carta poder notariada', obligatorio: false, condicion: 'Solo si el predio es de otra persona', para: 'moral' }] }))
    await page.goto('/ayuda')
    await expect(page.getByRole('heading', { name: 'Preguntas Frecuentes', level: 1 })).toBeVisible({ timeout: 15_000 })
    await page.getByText('¿Cuáles son los requisitos para solicitar la cédula catastral?').click()
    await expect(page.getByText('Instrumento público o carta poder notariada, para personas morales (opcional).', { exact: true })).toBeVisible()
    await revisar(page)
  })

  for (const [ruta, titulo] of [
    ['/privacidad', 'Aviso de privacidad'],
    ['/terminos', 'Términos y condiciones'],
    ['/accesibilidad', 'Declaración de accesibilidad'],
  ] as const) {
    test(`Accesibilidad · ${titulo}, tema ${tema}`, async ({ page }) => {
      await conTema(page, tema)
      await simularApi(page)
      await page.goto(ruta)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible({ timeout: 15_000 })
      await revisar(page)
    })
  }
}
