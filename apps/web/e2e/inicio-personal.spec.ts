import { expect, test } from '@playwright/test'

import { sinBrincos } from './sinBrincos'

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
    if (rol === 'ADM') await expect(page.getByRole('region', { name: 'Bandeja de trabajo' })).toHaveCount(0)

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
    await page.route('**/api/v1/tramites?**', (peticion) => peticion.fulfill({ json: { elementos: [], total: 0 } }))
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

for (const rol of ['GES', 'DIR'] as const) {
  test(`KAT-24: ${rol} ve trabajo pendiente y enlaces al caso o al editor`, async ({ page }, info) => {
    await page.setViewportSize({ width: info.project.name === 'telefono' ? 360 : 1280, height: 800 })
    const permisos = rol === 'GES' ? ['predio:trazar:ot'] : ['movimiento:autorizar:todos', 'cobro:autorizar:todos', 'cedula:firmar:todos']
    await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
      json: { rol, nombre: 'Personal demo', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', ...permisos] },
    }))
    await page.route('**/api/v1/panel/resumen', (peticion) => peticion.fulfill({ json: {} }))
    const base = { fecha_solicitud: '2026-12-01T12:00:00Z', fecha_limite: '2026-12-09', titular: 'Demo Ciudadano' }
    const elementos = rol === 'GES' ? [
      { ...base, folio: 'CAT-2026-000041', tipo: 'alta', estado: 'pagado', mio: true, dias_habiles: 1, orden: { id: 42, estado: 'abierta' } },
      { ...base, folio: 'CAT-2026-000042', tipo: 'baja', estado: 'en_revision', mio: true, dias_habiles: 8, devolucion: 'Adjuntar el croquis actualizado' },
    ] : [
      { ...base, folio: 'CAT-2026-000043', tipo: 'alta', estado: 'en_revision', dias_habiles: -1 },
      { ...base, folio: 'CAT-2026-000044', tipo: 'fusion', estado: 'por_autorizar', dias_habiles: 5, orden: { id: 44, estado: 'por_autorizar' } },
      { ...base, folio: 'CAT-2026-000046', tipo: 'cambio_propietario', estado: 'por_autorizar', dias_habiles: 5, orden: { id: 46, estado: 'por_autorizar', oposicion_hasta: '2026-12-28' } },
      { ...base, folio: 'CAT-2026-000045', tipo: 'cedula', estado: 'por_autorizar', dias_habiles: 3 },
    ]
    await page.route('**/api/v1/tramites?**', (peticion) => {
      const parametros = new URL(peticion.request().url()).searchParams
      // #685: el Gestor también cuenta los casos libres (solo el total).
      if (rol === 'GES' && parametros.get('caso') === 'libres') return peticion.fulfill({ json: { elementos: [], total: 3 } })
      // #826: el Director pide todos los cobros por autorizar en una sola consulta; aquí son 12, más de los 8 de antes.
      if (rol === 'DIR' && parametros.get('caso') === 'cobros') {
        const cobros = Array.from({ length: 12 }, (_, i) => ({ ...base, folio: `CAT-2026-0001${String(i).padStart(2, '0')}`, tipo: 'alta', estado: 'en_revision', dias_habiles: 4 }))
        const pagina = Number(parametros.get('pagina') ?? 1)
        const cuantos = Number(parametros.get('por_pagina') ?? 20)
        return peticion.fulfill({ json: { elementos: cobros.slice((pagina - 1) * cuantos, pagina * cuantos), total: cobros.length } })
      }
      expect(parametros.get('caso')).toBe(rol === 'GES' ? 'mios' : null)
      expect(parametros.get('abiertos')).toBe('true')
      return peticion.fulfill({ json: { elementos, total: elementos.length } })
    })
    // #826: ya no se consulta el cobro de cada caso.
    const porCaso: string[] = []
    await page.route('**/api/v1/tramites/*/cobros', (peticion) => (porCaso.push(peticion.request().url()), peticion.fulfill({ status: 404 })))
    await page.route('**/api/v1/ordenes-trabajo/42', (peticion) => peticion.fulfill({ status: 404 }))
    await page.goto('/personal')
    const tablero = page.getByRole('region', { name: 'Bandeja de trabajo' })
    const bloque = (titulo: RegExp) => tablero.getByRole('heading', { name: titulo }).locator('..')
    if (rol === 'GES') {
      await expect(tablero.getByRole('link', { name: /Casos libres/ })).toContainText('3')
      await expect(bloque(/Mis casos abiertos/).getByRole('link', { name: 'CAT-2026-000041' })).toBeVisible()
      await expect(bloque(/Devueltos por Direcci.n/)).toContainText('Adjuntar el croquis actualizado')
      await expect(bloque(/Vencen pronto/).getByRole('link', { name: 'CAT-2026-000041' })).toBeVisible()
      await bloque(/rdenes por trazar/).getByRole('link', { name: 'Abrir orden de CAT-2026-000041' }).click()
      await expect(page).toHaveURL(/\/personal\/ordenes\/42$/)
    } else {
      await expect(bloque(/Órdenes por autorizar/).getByRole('link', { name: 'Abrir orden de CAT-2026-000044' })).toHaveAttribute('href', '/personal/ordenes/44')
      await expect(bloque(/Órdenes por autorizar/).getByText('Espera el plazo de oposición')).toHaveCount(1) // #702: solo el cambio de propietario
      await expect(bloque(/Documentos por firmar/).getByRole('link', { name: 'CAT-2026-000045' })).toBeVisible()
      await expect(bloque(/Casos vencidos/).getByRole('link', { name: 'CAT-2026-000043' })).toBeVisible()
      const cobros = bloque(/Cobros por autorizar/)
      await expect(cobros.getByRole('link', { name: 'CAT-2026-000100' })).toHaveAttribute('href', '/personal/bandeja/CAT-2026-000100')
      await expect(cobros).not.toContainText('Se verificaron')
      await cobros.getByRole('link', { name: 'Ver los 12 cobros por autorizar' }).click()
      await expect(page).toHaveURL(/caso=cobros/)
      await expect(page.getByRole('navigation', { name: 'Casos' }).getByRole('link', { name: 'Cobros por autorizar' })).toHaveAttribute('aria-current', 'page')
      const tabla = page.getByRole('table', { name: 'Bandeja de trámites' })
      await expect(tabla.getByRole('link', { name: 'CAT-2026-000111' })).toBeVisible()
      await expect(tabla.getByRole('row').filter({ hasText: /CAT-2026-0001\d\d/ })).toHaveCount(12)
      expect(porCaso).toEqual([])
    }
  })
}

test('KAT-29: el Administrador consulta casos recientes y vencidos desde la portada', async ({ page }) => {
  const errores: string[] = []
  page.on('pageerror', (error) => errores.push(error.message))
  page.on('console', (mensaje) => {
    if (mensaje.type() === 'error') errores.push(mensaje.text())
  })

  await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
    json: {
      rol: 'ADM', nombre: 'María Flores', elevada: true, segundo_factor: true, tiene_efirma: false,
      permisos: ['tramite:ver:todos', 'caso:reasignar:todos', 'usuario:administrar:todos'],
    },
  }))
  await page.route('**/api/v1/panel/resumen', (peticion) => peticion.fulfill({
    json: { usuarios: { por_rol_estado: [], altas_30_dias: [] } },
  }))
  await page.route('https://api.open-meteo.com/v1/forecast?**', (peticion) =>
    peticion.fulfill({ json: { current: { temperature_2m: 27.4, weather_code: 3, is_day: 1 } } }))

  const elementos = [
    { folio: 'CAT-2026-000052', tipo: 'cedula', estado: 'por_autorizar', titular: 'Titular reciente', fecha_solicitud: '2026-12-09T12:00:00Z', fecha_limite: '2026-12-15', dias_habiles: 3 },
    { folio: 'CAT-2026-000051', tipo: 'alta', estado: 'en_revision', titular: 'Titular del caso vencido', fecha_solicitud: '2026-12-01T12:00:00Z', fecha_limite: '2026-12-09', dias_habiles: -1, orden: { id: 51, estado: 'por_autorizar' } },
  ]
  let responder = () => {}
  const espera = new Promise<void>((resolver) => { responder = resolver })
  await page.route('**/api/v1/tramites?**', async (peticion) => {
    const parametros = new URL(peticion.request().url()).searchParams
    expect(parametros.get('caso')).toBeNull()
    expect(parametros.get('abiertos')).toBe('true')
    await espera
    return peticion.fulfill({ json: { elementos, total: elementos.length } })
  })
  const consultasDeAutorizacion: string[] = []
  await page.route(/\/api\/v1\/(?:tramites\/[^/]+\/cobros|valores\/propuestas)(?:\?|$)/, (peticion) => {
    consultasDeAutorizacion.push(new URL(peticion.request().url()).pathname)
    return peticion.fulfill({ status: 403 })
  })

  await page.goto('/personal')
  await expect(page.getByRole('region', { name: 'Cargando bandeja de trabajo' })).toHaveAttribute('aria-busy', 'true')
  const tablero = page.getByRole('region', { name: 'Bandeja de trabajo' })
  await sinBrincos(page, {
    saludo: page.getByRole('heading', { name: 'Bienvenido, María Flores' }),
    fecha: page.getByRole('region', { name: 'Fecha' }),
  }, async () => {
    responder()
    await expect(tablero).toBeVisible()
  })

  const recientes = tablero.getByRole('heading', { name: 'Casos recientes' }).locator('..')
  const vencidos = tablero.getByRole('heading', { name: 'Casos vencidos' }).locator('..')
  await expect(recientes.getByRole('list').getByRole('link')).toHaveText(['CAT-2026-000052', 'CAT-2026-000051'])
  await expect(recientes.getByRole('link', { name: 'Ver bandeja de trámites' })).toHaveAttribute('href', '/personal/bandeja?pagina=1')
  await expect(vencidos.getByRole('link', { name: 'CAT-2026-000051' })).toHaveAttribute('href', '/personal/bandeja/CAT-2026-000051')
  await expect(vencidos.getByRole('listitem')).toHaveCount(1)
  await expect(tablero.getByRole('heading')).toHaveText(['Casos recientes', 'Casos vencidos'])
  await expect(tablero.getByRole('button')).toHaveCount(0)
  await expect(page.getByRole('list', { name: 'Indicadores del personal' })).toBeVisible()
  expect(consultasDeAutorizacion).toEqual([])
  expect(errores).toEqual([])
})

test('#496: el Director ve las propuestas de zonas y valores por autorizar', async ({ page }, info) => {
  await page.setViewportSize({ width: info.project.name === 'telefono' ? 360 : 1280, height: 800 })
  await page.route('**/api/v1/sesiones/actual', (peticion) => peticion.fulfill({
    json: { rol: 'DIR', nombre: 'Personal demo', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'valor:autorizar:todos'] },
  }))
  await page.route('**/api/v1/panel/resumen', (peticion) => peticion.fulfill({ json: {} }))
  await page.route('**/api/v1/tramites?**', (peticion) => peticion.fulfill({ json: { elementos: [], total: 0 } }))
  const propuesta = (id: number, descripcion: string, mia = false) => ({
    id, tipo: 'manzana', descripcion, motivo: 'Alta sin manzana', desde: '2026-12-10', afectados: 1, estado: 'por_autorizar', motivo_decision: null, mia,
  })
  // La que propuso el mismo Director no cuenta: no la puede decidir.
  let lista = [propuesta(1, 'Manzana 027 en Región 02-12 · orden 1'), propuesta(2, 'Zona habitacional media en Centro'), propuesta(3, 'Propia', true)]
  await page.route('**/api/v1/valores/propuestas?**', (peticion) => {
    expect(new URL(peticion.request().url()).searchParams.get('estado')).toBe('por_autorizar')
    return peticion.fulfill({ json: lista })
  })
  await page.goto('/personal')
  const bloque = page.getByRole('region', { name: 'Bandeja de trabajo' }).getByRole('heading', { name: 'Zonas y valores por autorizar' }).locator('..')
  await expect(bloque.getByRole('listitem')).toHaveText(['Manzana 027 en Región 02-12 · orden 1', 'Zona habitacional media en Centro'])
  await expect(bloque.getByRole('link', { name: 'Revisar las 2 propuestas' })).toHaveAttribute('href', '/personal/valores?estado=por_autorizar')

  lista = [propuesta(3, 'Propia', true)]
  await page.reload()
  await expect(bloque.getByText('No hay propuestas por autorizar.')).toBeVisible()
  await expect(bloque.getByRole('link', { name: 'Zonas y valores' })).toBeVisible()
})
