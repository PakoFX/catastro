import { expect, test } from '@playwright/test'

// MIG-11 (#310): la Bandeja muestra el paso real de un movimiento con plano según su orden de trabajo. API simulada.
const renglon = (folio: string, tipo: string, estado: string, orden: { id: number; estado: string } | null) => ({
  folio,
  tipo,
  estado,
  fecha_solicitud: '2026-12-09T09:00:00Z',
  fecha_limite: '2026-12-31',
  titular: 'DEMO CIU',
  clave: null,
  direccion: 'Calle Prueba 12',
  asignado: 'DEMO GES',
  dias_habiles: 10,
  orden,
  mio: true,
})

test('MIG-11 · el alta pagada dice «Por trazar» y, enviada, «Plano por autorizar»', async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] } }),
  )
  await page.route('**/api/v1/tramites?*', (r) =>
    r.fulfill({
      json: {
        elementos: [
          renglon('CAT-2026-000901', 'alta', 'por_autorizar', { id: 1, estado: 'abierta' }),
          renglon('CAT-2026-000902', 'subdivision', 'por_autorizar', { id: 2, estado: 'por_autorizar' }),
          renglon('CAT-2026-000903', 'baja', 'por_autorizar', { id: 3, estado: 'por_autorizar' }),
        ],
        total: 3,
      },
    }),
  )
  await page.goto('/personal/bandeja')
  const fila = (folio: string) => page.getByRole('row').filter({ hasText: folio })
  await expect(fila('CAT-2026-000901')).toContainText('Por trazar')
  await expect(fila('CAT-2026-000902')).toContainText('Plano por autorizar')
  await expect(fila('CAT-2026-000903')).toContainText('Por autorizar') // la baja no se traza
  await expect(fila('CAT-2026-000903')).not.toContainText('Plano')
})
