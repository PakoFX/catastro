import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

// MIG-7 (#240): el Administrador ve la actividad de un usuario en la bitácora. API simulada.
const GES = { id: 42, correo: 'ges@demo.catastro.example' }

test('MIG-7 · la bitácora filtra por usuario, lo conserva en Solicitudes y nada brinca', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos', 'bitacora:leer:todos'] } }),
  )
  const pedidos: { ruta: string; usuario: string | null }[] = []
  await page.route('**/api/v1/bitacora/entidades**', (r) => r.fulfill({ json: { elementos: ['tramites.tramite'] } }))
  await page.route('**/api/v1/bitacora?**', (r) => {
    pedidos.push({ ruta: 'bitacora', usuario: new URL(r.request().url()).searchParams.get('usuario') })
    return r.fulfill({
      json: {
        elementos: [{ id: 1, accion: 'UPDATE', cambios: [], entidad: 'tramites.tramite', entidad_id: '7', fecha: '2026-12-09T15:00:00Z', usuario: GES }],
        total: 1,
      },
    })
  })
  await page.route('**/api/v1/solicitudes?**', (r) => {
    pedidos.push({ ruta: 'solicitudes', usuario: new URL(r.request().url()).searchParams.get('usuario') })
    return r.fulfill({ json: { elementos: [], total: 0 } })
  })
  await page.route(`**/api/v1/usuarios/${GES.id}`, (r) => r.fulfill({ status: 404, json: { title: 'No encontrado', status: 404 } }))

  await page.goto('/personal/bitacora')
  const tabla = page.getByRole('table', { name: 'Cambios en el sistema' })
  await expect(tabla.getByRole('link', { name: GES.correo })).toBeVisible()
  // #983: la tabla se nombra en español, no con su nombre técnico.
  await expect(tabla.getByRole('cell', { name: 'Trámites', exact: true })).toBeVisible()
  await expect(tabla.getByText('tramites.tramite')).toHaveCount(0)
  // El contenedor, no la tabla: en teléfono la tabla se desplaza dentro de él al enfocar el enlace.
  await sinBrincos(page, { marco: tabla.locator('xpath=..') }, async () => {
    await tabla.getByRole('link', { name: GES.correo }).click()
    await expect(page.getByText(`Actividad del usuario #${GES.id}`)).toBeVisible()
  })
  await expect(page).toHaveURL(/usuario=42/)
  expect(pedidos.at(-1)).toEqual({ ruta: 'bitacora', usuario: '42' })

  await page.getByRole('tab', { name: 'Solicitudes HTTP' }).click()
  await expect.poll(() => pedidos.at(-1)).toEqual({ ruta: 'solicitudes', usuario: '42' })
  await expect(page.getByText(`Actividad del usuario #${GES.id}`)).toBeVisible()

  await page.getByRole('button', { name: 'Quitar filtro' }).click()
  await expect.poll(() => pedidos.at(-1)).toEqual({ ruta: 'solicitudes', usuario: null })
  await expect(page.getByText('Actividad de')).toHaveCount(0)
})
