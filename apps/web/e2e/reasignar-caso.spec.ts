import { expect, test } from '@playwright/test'

// MIG-8 (#307): reasignar pide la lista sin quien ya lleva el caso, y el motivo no acepta cualquier texto. API simulada.
const FOLIO = 'CAT-2026-000905'

test('MIG-8 · la reasignación pide los Gestores del caso y un motivo con sentido', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'DIR', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'caso:reasignar:todos'] } }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO,
        tipo: 'cedula',
        estado: 'en_revision',
        fecha_solicitud: '2026-12-09T09:00:00Z',
        fecha_limite: '2026-12-31',
        titular: 'DEMO CIU',
        asignado: 'Gema Gestora',
        clave: null,
        direccion: 'Calle Prueba 12',
        eventos: [],
        requisitos: [],
      },
    }),
  )
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({ json: { asignado: 'Gema Gestora', mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] } }),
  )
  let pedidaCon: string | null = null
  await page.route('**/api/v1/casos/gestores**', (r) => {
    pedidaCon = new URL(r.request().url()).searchParams.get('folio')
    return r.fulfill({ json: [{ id: 7, nombre: 'Rosa Relevo', abiertos: 2 }] })
  })
  let reasignado: unknown
  await page.route(`**/api/v1/tramites/${FOLIO}/caso/reasignar`, (r) => {
    reasignado = r.request().postDataJSON()
    return r.fulfill({ json: { asignado: 'Rosa Relevo', mio: false, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [] } })
  })

  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect.poll(() => pedidaCon).toBe(FOLIO)
  await page.getByLabel('Gestor que lo recibe').click()
  await page.getByRole('option', { name: /Rosa Relevo/ }).click()
  await page.getByRole('button', { name: 'Reasignar' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Motivo').fill('aafwqf')
  await dialogo.getByRole('button', { name: 'Reasignar' }).click()
  await expect(dialogo.getByText('Explícalo con al menos 2 palabras y 10 caracteres')).toBeVisible()
  expect(reasignado).toBeUndefined()
  await dialogo.getByLabel('Motivo').fill('Se va de vacaciones')
  await dialogo.getByRole('button', { name: 'Reasignar' }).click()
  await expect(dialogo).toBeHidden()
  expect(reasignado).toEqual({ gestor: 7, motivo: 'Se va de vacaciones' })
})


for (const rol of ['GES', 'DIR'] as const) {
  test(`KAT-22: alta como ${rol} sin huecos ni acciones fuera de la tarjeta`, async ({ page }, info) => {
    await page.setViewportSize({ width: info.project.name === 'escritorio' ? 1280 : 768, height: 900 })
    const director = rol === 'DIR'
    await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({
      json: { rol, elevada: true, segundo_factor: true, tiene_efirma: false,
        permisos: ['tramite:ver:todos', director ? 'caso:reasignar:todos' : 'documento:revisar:todos'] },
    }))
    await page.route(`**/api/v1/tramites/${FOLIO}`, (r) => r.fulfill({ json: {
      folio: FOLIO, tipo: 'alta', estado: 'en_revision', fecha_solicitud: '2026-12-09T09:00:00Z',
      fecha_limite: '2026-12-31', titular: 'DEMO CIU', clave: null,
      direccion: director ? null : 'Calle Prueba 12', requisitos: [],
      eventos: Array.from({ length: 8 }, (_, i) => ({ a: 'en_revision', creado_en: `2026-12-09T0${i}:00:00Z` })),
    } }))
    await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) => r.fulfill({ json: {
      mio: !director, falta_aceptar: false, visitas: [], tipos_documento: [], movimientos: [],
    } }))
    await page.route('**/api/v1/casos/gestores**', (r) => r.fulfill({ json: [
      { id: 7, nombre: 'Rosa Relevo con un nombre muy largo que debe caber en la tarjeta del expediente', abiertos: 2 },
    ] }))
    await page.goto(`/personal/bandeja/${FOLIO}`)
    const tarjeta = (titulo: string) => page.getByRole('heading', { name: titulo, exact: true }).locator('..')
    const caso = tarjeta('Caso')
    await expect(caso).toContainText(director ? 'El caso aún no tiene Gestor asignado.' : 'Lo llevas tú.')
    const expediente = (await tarjeta('Expediente').boundingBox())!
    const panelCaso = (await caso.boundingBox())!
    // #685: la barra del caso va arriba del expediente, con el mismo espacio que entre tarjetas.
    expect(expediente.y - panelCaso.y - panelCaso.height).toBeCloseTo(24, 0)
    await expect(page.getByRole('main')).not.toContainText(/·\s*—|tu expediente/i)
    if (!director) await expect(page.getByText('Calle Prueba 12', { exact: true })).toBeVisible()
    if (director) {
      const asignar = tarjeta('Asignar caso')
      await asignar.getByRole('combobox').click()
      await page.getByRole('option', { name: /Rosa Relevo/ }).click()
      const boton = asignar.getByRole('button', { name: 'Asignar', exact: true })
      await expect(boton).toBeEnabled()
      const tarjetaBox = (await asignar.boundingBox())!
      const botonBox = (await boton.boundingBox())!
      expect(botonBox.x + botonBox.width).toBeLessThan(tarjetaBox.x + tarjetaBox.width)
      expect(botonBox.y + botonBox.height).toBeLessThan(tarjetaBox.y + tarjetaBox.height)
    }
  })
}
