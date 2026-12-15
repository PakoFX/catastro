import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

// #1089: el Gestor filtra «Identidades por validar» por estado y tipo de persona, como en la Bandeja. Sin filtro ve lo
// que espera revisión; una rechazada se encuentra sin saber su correo ni su CURP. API simulada.
const cuenta = (usuario_id: number, nombre: string, estado: string, tipo_persona = 'fisica') => ({
  usuario_id, tipo_persona, nombre, identificador: 'RUAA900101MVZZZN09', correo: `${usuario_id}@correo.mx`, estado,
  enviada_en: '2026-12-10T18:00:00Z', decidio: null, decidida_en: null,
})
const CUENTAS = [cuenta(1, 'ANA RUIZ', 'por_revisar'), cuenta(2, 'LUIS PAZ', 'rechazada'), cuenta(3, 'EVA SOL', 'observada')]

test('#1089 · el Gestor filtra las identidades por estado y tipo de persona', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['identidad:validar:todos'] } }),
  )
  const pedidos: string[] = []
  await page.route(/\/api\/v1\/identidades(\?.*)?$/, (r) => {
    const q = new URL(r.request().url()).searchParams
    pedidos.push(q.toString())
    const estado = q.get('estado')
    const tipo = q.get('tipo')
    return r.fulfill({ json: CUENTAS.filter((c) => (estado === 'todas' || c.estado === estado) && (!tipo || c.tipo_persona === tipo)) })
  })

  await page.goto('/personal/identidades')
  // Sin filtro: solo lo que espera revisión.
  await expect(page.getByRole('combobox', { name: 'Estado' })).toHaveText('Por revisar')
  await expect(page.getByRole('button', { name: /ANA RUIZ/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /LUIS PAZ/ })).toHaveCount(0)
  expect(pedidos.at(-1)).toBe('estado=por_revisar')
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])

  // Las rechazadas aparecen sin escribir nada.
  await page.getByRole('combobox', { name: 'Estado' }).click()
  await page.getByRole('option', { name: 'Rechazadas' }).click()
  await expect(page.getByRole('button', { name: /LUIS PAZ/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /ANA RUIZ/ })).toHaveCount(0)
  await expect(page).toHaveURL(/estado=rechazada/)

  // Con persona moral no hay ninguna rechazada: el mensaje dice qué filtro está puesto.
  await page.getByRole('combobox', { name: 'Tipo de persona' }).click()
  await page.getByRole('option', { name: 'Moral' }).click()
  await expect(page.getByText('No hay cuentas en «rechazadas» de persona moral.')).toBeVisible()
  expect(pedidos.at(-1)).toBe('estado=rechazada&tipo=moral')

  // Buscar una cuenta, sin elegir estado, la encuentra en cualquiera.
  await page.goto('/personal/identidades?buscar=3%40correo.mx')
  await expect(page.getByRole('combobox', { name: 'Estado' })).toHaveText('Todas')
  expect(pedidos.at(-1)).toBe('buscar=3%40correo.mx&estado=todas')
})
