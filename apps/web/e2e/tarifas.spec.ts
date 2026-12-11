import { expect, test, type Page } from '@playwright/test'

// #625 y #860: un renglón por concepto; cambiar el precio, ver el historial, corregir o cancelar el cambio programado y
// retirar un concepto con confirmación. API simulada.
const hoy = new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })
const mas = (dias: number) => {
  const d = new Date(`${hoy}T12:00:00`)
  d.setDate(d.getDate() + dias)
  return d.toISOString().slice(0, 10)
}
const tarifa = (id: number, concepto: string, monto: string, desde: string, hasta: string | null, vigente: boolean) => ({
  id,
  tipo_tramite: 'cedula',
  concepto,
  monto,
  unidad_cobro: 'MXN',
  vigencia_desde: desde,
  vigencia_hasta: hasta,
  vigente,
})
const programada = tarifa(3, 'Cédula catastral', '1100.00', mas(10), null, false)
const vigente = tarifa(2, 'Cédula catastral', '969.98', '2026-01-01', mas(9), true)
const anterior = tarifa(1, 'Cédula catastral', '900.00', '2025-01-01', '2025-12-31', false)
const constancia = tarifa(7, 'Constancia de no adeudo', '250.00', '2026-01-01', null, true)

async function preparar(page: Page) {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['catalogo:administrar:todos'] } }),
  )
  const pedidos: { metodo: string; ruta: string; cuerpo: unknown }[] = []
  await page.route('**/api/v1/tarifas**', (r) => {
    const q = r.request()
    const url = new URL(q.url())
    if (q.method() === 'GET' && url.pathname.endsWith('/tarifas/conceptos')) {
      const elementos = [
        { tipo_tramite: 'cedula', concepto: 'Cédula catastral', vigente, programada, ultimo_dia: null, versiones: 3 },
        { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', vigente: constancia, programada: null, ultimo_dia: null, versiones: 1 },
      ]
      return r.fulfill({ json: { elementos, total: elementos.length } })
    }
    if (q.method() === 'GET') {
      pedidos.push({ metodo: 'GET', ruta: url.pathname + url.search, cuerpo: null })
      const elementos = [programada, vigente, anterior]
      return r.fulfill({ json: { elementos, total: elementos.length } })
    }
    pedidos.push({ metodo: q.method(), ruta: url.pathname, cuerpo: q.postDataJSON() })
    if (q.method() === 'PUT') return r.fulfill({ json: { ...programada, monto: '1050.00', vigencia_desde: mas(15) } })
    if (q.method() === 'POST' && url.pathname.endsWith('/tarifas')) return r.fulfill({ status: 201, json: tarifa(9, 'Constancia de no adeudo', '300.00', mas(1), null, false) })
    return r.fulfill({ status: 204 })
  })
  await page.goto('/personal/tarifas')
  await expect(page.getByRole('table', { name: 'Tarifas' })).toBeVisible()
  return pedidos
}

test('#860 · un renglón por concepto con el precio de hoy y el cambio programado', async ({ page }) => {
  await preparar(page)
  const tabla = page.getByRole('table', { name: 'Tarifas' })
  await expect(tabla.getByRole('row')).toHaveCount(3) // encabezado + 2 conceptos, no 4 versiones
  const cedula = tabla.getByRole('row', { name: /Cédula catastral/ })
  await expect(cedula).toContainText('$969.98')
  await expect(cedula).toContainText(/Cambia a \$1,100\.00 el/)
  await expect(tabla.getByRole('row', { name: /Constancia de no adeudo/ })).toContainText('Sin cambios programados')
  // Solo el concepto con un cambio programado se corrige o se cancela.
  await expect(page.getByRole('button', { name: /Corregir el cambio programado/ })).toHaveCount(1)
  await expect(page.getByRole('button', { name: /Cancelar el cambio programado/ })).toHaveCount(1)
})

test('#860 · el historial solo se consulta y filtra por concepto', async ({ page }) => {
  const pedidos = await preparar(page)
  await page.getByRole('button', { name: 'Ver el historial de Cédula catastral' }).click()
  const historial = page.getByRole('dialog', { name: /Historial de «Cédula catastral»/ })
  await expect(historial.getByRole('row')).toHaveCount(4)
  await expect(historial.getByText('Anterior')).toBeVisible()
  await expect(historial.getByRole('button', { name: /Cancelar|Corregir|Retirar/ })).toHaveCount(0)
  expect(pedidos.some((p) => p.metodo === 'GET' && p.ruta.includes('concepto=C%C3%A9dula+catastral'))).toBe(true)
})

test('#860 · cambiar el precio, corregir y cancelar el cambio programado, y retirar con confirmación', async ({ page }) => {
  const pedidos = await preparar(page)

  await page.getByRole('button', { name: 'Cambiar el precio de Constancia de no adeudo' }).click()
  const cambio = page.getByRole('dialog', { name: /Cambiar el precio de «Constancia de no adeudo»/ })
  await expect(cambio.getByLabel('Concepto')).toHaveCount(0)
  await cambio.getByLabel('Precio nuevo (MXN)').fill('300')
  await cambio.getByLabel('Vigente desde').fill(mas(1))
  await cambio.getByRole('button', { name: 'Publicar' }).click()
  await expect(cambio).toBeHidden()
  await expect(page.getByText('Precio nuevo publicado')).toBeVisible()

  await page.getByRole('button', { name: /Corregir el cambio programado/ }).click()
  const editar = page.getByRole('dialog', { name: /Corregir el cambio/ })
  await expect(editar.getByLabel('Precio (MXN)')).toHaveValue('1100.00')
  await editar.getByLabel('Precio (MXN)').fill('1050')
  await editar.getByLabel('Vigente desde').fill(mas(15))
  await editar.getByRole('button', { name: 'Guardar' }).click()
  await expect(editar).toBeHidden()

  await page.getByRole('button', { name: /Cancelar el cambio programado/ }).click()
  const cancelar = page.getByRole('dialog', { name: 'Cancelar el cambio programado' })
  await cancelar.getByRole('button', { name: 'Cancelar cambio' }).click()
  await expect(cancelar).toBeHidden()

  // Retirar la cédula toma la versión sin fin (la programada) y pide la confirmación.
  await page.getByRole('button', { name: 'Retirar Cédula catastral' }).click()
  const fin = page.getByRole('dialog', { name: /Retirar «Cédula catastral»/ })
  await expect(fin.getByLabel('Último día de cobro')).toHaveValue(mas(10))
  await fin.getByLabel('Último día de cobro').fill(mas(30))
  await fin.getByRole('button', { name: 'Retirar concepto' }).click()
  await expect(fin.getByText('Confirma que el concepto se retira')).toBeVisible()
  await fin.getByLabel('Entiendo que el concepto se queda sin precio').check()
  await fin.getByRole('button', { name: 'Retirar concepto' }).click()
  await expect(fin).toBeHidden()

  expect(pedidos.filter((p) => p.metodo !== 'GET')).toEqual([
    { metodo: 'POST', ruta: '/api/v1/tarifas', cuerpo: { tipo_tramite: 'no_adeudo', concepto: 'Constancia de no adeudo', monto: '300', vigente_desde: mas(1) } },
    { metodo: 'PUT', ruta: '/api/v1/tarifas/3', cuerpo: { monto: '1050', vigente_desde: mas(15) } },
    { metodo: 'DELETE', ruta: '/api/v1/tarifas/3', cuerpo: null },
    { metodo: 'POST', ruta: '/api/v1/tarifas/3/fin', cuerpo: { ultimo_dia: mas(30), retirar: true } },
  ])
})
