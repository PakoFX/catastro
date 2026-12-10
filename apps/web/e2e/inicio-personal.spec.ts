import { expect, test } from '@playwright/test'

for (const [rol, nombre] of [
  ['GES', 'Ana Pérez'],
  ['DIR', 'Luis García'],
  ['ADM', 'María Flores'],
]) {
  test(`el inicio de ${rol} muestra el nombre de la cuenta`, async ({ page }) => {
    await page.route('https://api.open-meteo.com/v1/forecast?**', (ruta) =>
      ruta.fulfill({ json: { current: { temperature_2m: 27.4, weather_code: 3, is_day: 1 } } }))
    await page.route('**/api/v1/sesiones/actual', (ruta) => ruta.fulfill({
      json: { rol, nombre, elevada: true, segundo_factor: true, tiene_efirma: false, permisos: [] },
    }))
    await page.route('**/api/v1/panel/resumen', (ruta) => ruta.fulfill({
      json: rol === 'DIR' ? { solicitudes_24h: { total: 2309, errores_5xx: 0, p95_ms: 244 } } : {},
    }))
    await page.goto('/personal')

    const saludo = page.getByRole('heading', { name: `Bienvenido, ${nombre}`, level: 1 })
    await expect(saludo).toBeVisible()

    if (rol === 'DIR') {
      const fecha = page.getByRole('region', { name: 'Fecha' })
      const clima = page.getByRole('region', { name: 'Clima actual' })
      await expect(fecha.locator('time')).toBeVisible()
      await expect(clima.getByText('27 °C')).toBeVisible()
      const medidasFecha = await fecha.boundingBox()
      const medidasClima = await clima.boundingBox()
      expect(medidasFecha?.height).toBe(medidasClima?.height)
      expect(medidasFecha!.height).toBeLessThan(100)
      expect(medidasFecha?.width).toBe(medidasClima?.width)
      if ((page.viewportSize()?.width ?? 0) >= 1024) {
        const encabezado = await saludo.locator('..').boundingBox()
        expect(medidasFecha!.height).toBeCloseTo(encabezado!.height, 1)
      }
      const fondo = await fecha.evaluate((elemento) => getComputedStyle(elemento).backgroundColor)
      await expect(clima).toHaveCSS('background-color', fondo)
      await expect(clima).toHaveCSS('border-left-width', '2px')
      expect(medidasClima?.x).toBeCloseTo(medidasFecha!.x + medidasFecha!.width, 1)

      const solicitudes = page.getByRole('listitem').filter({ hasText: 'Solicitudes en 24 h' }).locator(':scope > div')
      const latencia = page.getByRole('listitem').filter({ hasText: 'Latencia p95' }).locator(':scope > div')
      await expect(solicitudes).toBeVisible()
      await expect(latencia).toBeVisible()
      expect((await solicitudes.boundingBox())?.height).toBe((await latencia.boundingBox())?.height)
      expect((await solicitudes.boundingBox())?.width).toBe((await latencia.boundingBox())?.width)
      const pie = page.getByRole('contentinfo')
      await expect(pie).toHaveCSS('border-top-width', '0px')
      await expect(pie).toBeVisible()
    }
  })
}

for (const rol of ['GES', 'DIR', 'ADM'] as const) {
  test(`KAT-9: ${rol} puede reintentar el resumen tras un 500`, async ({ page }, info) => {
    await page.setViewportSize({ width: info.project.name === 'telefono' ? 360 : 1280, height: 800 })
    const permisos = rol === 'GES' ? ['tramite:ver:todos', 'predio:trazar:ot']
      : rol === 'ADM' ? ['usuario:administrar:todos'] : ['bitacora:leer:todos']
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
      json: { rol, nombre: 'Personal demo', elevada: true, segundo_factor: true, tiene_efirma: false, permisos },
    }))
    await page.route('https://api.open-meteo.com/v1/forecast?**', (peticion) => peticion.fulfill({ status: 503 }))
    let responder = () => {}
    const espera = new Promise<void>((resolver) => { responder = resolver })
    let corregido = false
    await page.route('**/api/v1/panel/resumen', async (peticion) => {
      await espera
      if (!corregido) return peticion.fulfill({
        status: 500,
        contentType: 'application/problem+json',
        json: { type: 'error-prueba', title: 'Error al cargar el resumen', status: 500 },
      })
      return peticion.fulfill({
        json: rol === 'ADM' ? { usuarios: { por_rol_estado: [], altas_30_dias: [] } }
          : rol === 'DIR' ? { solicitudes_24h: { total: 12, errores_5xx: 0, p95_ms: 244 } }
            : {},
      })
    })
    await page.goto('/personal')
    const indicadores = page.getByRole('list', { name: 'Indicadores del personal' })
    if (rol === 'GES') {
      await expect(page.getByRole('link', { name: 'Mis casos' })).toHaveAttribute('href', /caso=mios/)
      await expect(page.getByRole('link', { name: /Órdenes de trabajo/ })).toHaveAttribute('href', '/personal/ordenes')
      await expect(indicadores).toHaveCount(0)
    } else {
      await expect(indicadores).toHaveAttribute('aria-busy', 'true')
      await expect(indicadores.locator('[data-slot="skeleton"]')).toHaveCount(2)
    }
    responder()
    const alerta = page.getByRole('alert').filter({ hasText: 'Error al cargar el resumen' })
    await expect(alerta).toBeVisible()
    corregido = true
    await page.getByRole('button', { name: 'Reintentar', exact: true }).click()
    await expect(alerta).toHaveCount(0)
    if (rol === 'GES') await expect(page.getByRole('link', { name: 'Mis casos' })).toBeVisible()
    else await expect(indicadores).toHaveAttribute('aria-busy', 'false')
  })
}
