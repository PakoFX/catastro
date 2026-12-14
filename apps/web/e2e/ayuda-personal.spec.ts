import { expect, test } from '@playwright/test'

// #686: el personal tiene su propia Ayuda, dentro del backoffice; la del ciudadano dice los requisitos reales.

test('#686 · el botón de Ayuda del personal abre /personal/ayuda sin salir del backoffice', async ({ page }) => {
  await page.route('**/api/v1/**', (r) => r.fulfill({ json: {} }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'GES', nombre: 'Demo GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] },
  }))
  await page.route('**/api/v1/tramites?**', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.goto('/personal')
  await page.getByRole('link', { name: 'Ayuda', exact: true }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/personal/ayuda')
  await expect(page.getByRole('heading', { name: 'Ayuda del personal' })).toBeVisible()
  // Sigue en el backoffice: su menú de secciones y su barra.
  await expect(page.getByRole('navigation', { name: 'Secciones' })).toBeVisible()
  // En la propia Ayuda el botón ya no se muestra.
  await expect(page.getByRole('link', { name: 'Ayuda', exact: true })).toHaveCount(0)
  for (const titulo of ['Casos', 'Documentos', 'Estados y plazos', 'Identidades', 'Seguridad']) {
    await expect(page.getByRole('heading', { name: titulo, exact: true })).toBeVisible()
  }
  await page.getByText('¿Cómo tomo un caso y qué pasa si nadie lo toma?').click()
  await expect(page.getByText('Gestor activo que menos casos', { exact: false })).toBeVisible()
  await page.getByText('¿Qué es «Cotejar escritura»?').click()
  await expect(page.getByText('solo se aprueba si nombra al titular', { exact: false })).toBeVisible()
})

test('#686 · la Ayuda del ciudadano pide lo que pide el catálogo y no promete validez oficial', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401 }))
  // #636: los documentos salen del catálogo (GET /tramites/requisitos), como en la ficha del servicio.
  await page.route('**/api/v1/tramites/requisitos?*', (r) =>
    r.fulfill({
      json: [
        { nombre: 'Escritura o título de propiedad', obligatorio: true, condicion: null, para: null },
        { nombre: 'Identificación oficial (INE)', obligatorio: true, condicion: null, para: 'fisica' },
        { nombre: 'Instrumento público o carta poder notariada', obligatorio: false, condicion: 'Solo si el predio es de otra persona', para: 'moral' },
      ],
    }))
  await page.goto('/ayuda')
  await page.getByText('¿Cuáles son los requisitos para solicitar la cédula catastral?').click()
  const respuesta = page.locator('details[open]')
  await expect(respuesta.getByText('Identificación oficial (INE), para personas físicas.')).toBeVisible()
  await expect(respuesta.getByText('Escritura o título de propiedad.')).toBeVisible()
  await expect(respuesta.getByText('Instrumento público o carta poder notariada, para personas morales (opcional).')).toBeVisible()
  await expect(respuesta.getByText(/croquis|Fotografías|Recibo del impuesto predial/)).toHaveCount(0)
  await expect(page.getByText('plena validez', { exact: false })).toHaveCount(0)
  await page.getByText('¿Los documentos descargados tienen validez oficial?').click()
  await expect(page.locator('details[open]').getByText('prototipo académico con datos ficticios', { exact: true })).toBeVisible()
})
