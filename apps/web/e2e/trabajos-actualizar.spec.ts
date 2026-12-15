import { expect, test } from '@playwright/test'

// #769: «Actualizar» en Trabajos en cola se nota: se deshabilita mientras consulta y la hora cambia al terminar. API simulada.
test('#769 · «Actualizar» se deshabilita mientras consulta y dice a qué hora quedó', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'ADM', permisos: ['trabajo:administrar:todos'], elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
  let lento = false
  let soltar = () => {}
  await page.route('**/api/v1/trabajos/resumen', (r) => r.fulfill({
    json: { pendiente: 0, en_curso: 0, fallido: 0, terminado: 3, descartado: 0 },
  }))
  await page.route('**/api/v1/trabajos?**', async (r) => {
    if (lento) await new Promise<void>((listo) => { soltar = listo })
    return r.fulfill({ json: { elementos: [], total: 0 } })
  })

  await page.goto('/personal/trabajos')
  const boton = page.getByRole('button', { name: 'Actualizar' })
  const hora = page.getByText(/^Actualizado a las /)
  await expect(hora).toBeVisible()
  await expect(boton).toBeEnabled()

  lento = true
  await boton.click()
  await expect(boton).toBeDisabled()
  await expect(page.getByText('Actualizando…')).toBeVisible()
  soltar()
  await expect(boton).toBeEnabled()
  await expect(hora).toBeVisible()
})

// #1047 y #1043: los trabajos de la cola y las tablas de la bitácora se ven con su nombre, no con el código.
test('#1047 · la columna «Tipo» de Trabajos en cola dice el nombre del trabajo', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'ADM', permisos: ['trabajo:administrar:todos'], elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
  await page.route('**/api/v1/trabajos/resumen', (r) => r.fulfill({
    json: { pendiente: 0, en_curso: 0, fallido: 0, terminado: 3, descartado: 0 },
  }))
  const trabajo = (id: number, tipo: string) => ({
    id, tipo, estado: 'terminado', intentos: 1, max_intentos: 5, ejecutar_en: '2026-12-14T10:00:00Z', terminado_en: '2026-12-14T10:00:01Z',
  })
  await page.route('**/api/v1/trabajos?**', (r) => r.fulfill({
    json: { elementos: [trabajo(1, 'repartir_casos'), trabajo(2, 'conciliar'), trabajo(3, 'vencer_observaciones')], total: 3 },
  }))
  await page.goto('/personal/trabajos')
  for (const nombre of ['Repartir casos', 'Conciliar pagos', 'Vencer observaciones']) {
    await expect(page.getByRole('cell', { name: nombre, exact: true })).toBeVisible()
  }
  await expect(page.getByText('repartir_casos')).toHaveCount(0)
})

test('#1043 · la gráfica de la bitácora del inicio del personal dice el nombre completo de cada tabla', async ({ page }) => {
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
    json: { rol: 'ADM', permisos: ['bitacora:leer:todos'], elevada: true, segundo_factor: true, tiene_efirma: false },
  }))
  await page.route('**/api/v1/panel/resumen', (r) => r.fulfill({
    json: {
      bitacora_7_dias: [
        { entidad: 'seguridad.codigo_recuperacion', total: 12 },
        { entidad: 'padron.predio_vinculado', total: 5 },
        { entidad: 'tramites.tramite', total: 3 },
      ],
      solicitudes_24h: { total: 10, errores_5xx: 0, p95_ms: 80 },
      usuarios: null,
    },
  }))
  await page.route('**/api/v1/trabajos/resumen', (r) => r.fulfill({
    json: { pendiente: 0, en_curso: 0, fallido: 0, terminado: 0, descartado: 0 },
  }))
  await page.goto('/personal')
  for (const nombre of ['Códigos de recuperación', 'Predios vinculados a cuentas', 'Trámites']) {
    await expect(page.locator('figure').getByText(nombre, { exact: true }).first()).toBeVisible()
  }
  await expect(page.getByText(/seguridad\.codigo_r/)).toHaveCount(0)
})
