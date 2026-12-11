import { expect, test, type Page } from '@playwright/test'

// #625: una versión programada se cancela y una sin fin recibe su último día de cobro. API simulada.
const hoy = new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })
const mas = (dias: number) => {
  const d = new Date(`${hoy}T12:00:00`)
  d.setDate(d.getDate() + dias)
  return d.toISOString().slice(0, 10)
}
const tarifa = (id: number, concepto: string, desde: string, hasta: string | null, vigente: boolean) => ({
  id,
  tipo_tramite: 'cedula',
  concepto,
  monto: '969.98',
  unidad_cobro: 'MXN',
  vigencia_desde: desde,
  vigencia_hasta: hasta,
  vigente,
})

async function preparar(page: Page) {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['catalogo:administrar:todos'] } }),
  )
  const pedidos: { metodo: string; ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/tarifas**', (r) => {
    const q = r.request()
    const ruta = new URL(q.url()).pathname
    if (q.method() === 'GET') {
      const elementos = [
        tarifa(3, 'Cédula catastral', mas(10), null, false),
        tarifa(2, 'Cédula catastral', '2026-01-01', mas(9), true),
        tarifa(1, 'Cédula catastral', '2025-01-01', '2025-12-31', false),
      ]
      return r.fulfill({ json: { elementos, total: elementos.length } })
    }
    pedidos.push({ metodo: q.method(), ruta, cuerpo: q.postDataJSON() })
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/tarifas')
  await expect(page.getByRole('table', { name: 'Tarifas' })).toBeVisible()
  return pedidos
}

test('#625 · solo la programada se cancela y solo la que no tiene fin se cierra', async ({ page }) => {
  const pedidos = await preparar(page)
  await expect(page.getByRole('button', { name: /Cancelar la versión/ })).toHaveCount(1)
  await expect(page.getByRole('button', { name: /Ponerle fin/ })).toHaveCount(1)

  await page.getByRole('button', { name: /Cancelar la versión/ }).click()
  const cancelar = page.getByRole('dialog', { name: 'Cancelar esta versión' })
  await cancelar.getByRole('button', { name: 'Cancelar versión' }).click()
  await expect(cancelar).toBeHidden()
  await expect(page.getByText('Versión cancelada')).toBeVisible()

  await page.getByRole('button', { name: /Ponerle fin/ }).click()
  const fin = page.getByRole('dialog', { name: /Dejar de cobrar/ })
  await expect(fin.getByLabel('Último día de cobro')).toHaveValue(mas(10))
  await fin.getByLabel('Último día de cobro').fill(mas(30))
  await fin.getByRole('button', { name: 'Ponerle fin' }).click()
  await expect(fin).toBeHidden()

  expect(pedidos).toEqual([
    { metodo: 'DELETE', ruta: '/api/v1/tarifas/3', cuerpo: null },
    { metodo: 'POST', ruta: '/api/v1/tarifas/3/fin', cuerpo: { ultimo_dia: mas(30) } },
  ])
})
