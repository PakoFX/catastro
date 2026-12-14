import { expect, test } from '@playwright/test'

// Fichas públicas de los servicios (#636): los documentos salen del catálogo. API simulada, sin base.
const catalogo = [
  { nombre: 'Escritura o título de propiedad', obligatorio: true, condicion: null, para: null },
  { nombre: 'Identificación oficial (INE)', obligatorio: true, condicion: null, para: 'fisica' },
  { nombre: 'Acta constitutiva', obligatorio: true, condicion: null, para: 'moral' },
  {
    nombre: 'Instrumento público o carta poder notariada',
    obligatorio: false,
    condicion: 'Solo si el predio es de otra persona: instrumento público o carta poder notariada',
    para: 'moral',
  },
]

test('#636 · RF-DOC-01 · la ficha de la constancia lista lo que pide el catálogo, sin el recibo predial', async ({ page }) => {
  const pedidos: string[] = []
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ status: 401, contentType: 'application/problem+json', body: '{"status":401}' }))
  await page.route('**/api/v1/tarifas/vigentes', (r) => r.fulfill({ json: { elementos: [], total: 0 } }))
  await page.route('**/api/v1/tramites/requisitos?*', (r) => {
    pedidos.push(new URL(r.request().url()).searchParams.get('tipo') ?? '')
    return r.fulfill({ json: catalogo })
  })
  await page.goto('/servicios/no_adeudo')

  const requisitos = page.getByRole('region', { name: 'Requisitos' })
  await expect(requisitos.getByRole('listitem')).toHaveCount(5)
  await expect(requisitos).toContainText('Identificación oficial (INE), para personas físicas.')
  await expect(requisitos).toContainText('Acta constitutiva, para personas morales.')
  // KAT-368: la representación de un predio ajeno, ahora desde el catálogo.
  await expect(requisitos).toContainText('Instrumento público o carta poder notariada, para personas morales (opcional).')
  await expect(requisitos).toContainText('Solo si el predio es de otra persona')
  // Lo que no es documento sigue en la ficha; el predial lo consulta el sistema.
  await expect(requisitos).toContainText('El predio debe estar al corriente en el impuesto predial.')
  await expect(requisitos).not.toContainText('recibo de predial')
  expect([...new Set(pedidos)]).toEqual(['no_adeudo'])
})
