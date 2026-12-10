import { expect, test } from '@playwright/test'

// MIG-9 (#308): el caso que el Director devolvió se distingue en la Bandeja y su devolución queda en el historial. API simulada.
const FOLIO = 'CAT-2026-000904'

test.beforeEach(async ({ page }) => {
  void page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos', 'documento:revisar:todos'] } }),
  )
})

test('MIG-9 · la Bandeja filtra los casos devueltos y dice el motivo', async ({ page }) => {
  const pedidos: string[] = []
  await page.route('**/api/v1/tramites?*', (r) => {
    pedidos.push(new URL(r.request().url()).searchParams.get('caso') ?? '')
    return r.fulfill({
      json: {
        elementos: [
          {
            folio: FOLIO,
            tipo: 'cedula',
            estado: 'pagado',
            fecha_solicitud: '2026-12-09T09:00:00Z',
            fecha_limite: '2026-12-31',
            titular: 'DEMO CIU',
            clave: null,
            direccion: 'Calle Prueba 12',
            asignado: 'DEMO GES',
            dias_habiles: 10,
            devolucion: 'Falta un demérito por esquina',
            orden: null,
            mio: true,
          },
        ],
        total: 1,
      },
    })
  })
  await page.goto('/personal/bandeja')
  await page.getByLabel('Caso').click()
  await page.getByRole('option', { name: 'Devueltos por el Director' }).click()
  await expect.poll(() => pedidos.at(-1)).toBe('devueltos')
  await expect(page.getByRole('row').filter({ hasText: FOLIO })).toContainText('Devuelto por el Director: Falta un demérito por esquina')
})

test('MIG-9 · el historial del caso dice cuándo lo devolvió el Director, por qué y cuándo volvió a él', async ({ page }) => {
  await page.route(`**/api/v1/tramites/${FOLIO}`, (r) =>
    r.fulfill({
      json: {
        folio: FOLIO,
        tipo: 'cedula',
        estado: 'por_autorizar',
        fecha_solicitud: '2026-12-09T09:00:00Z',
        fecha_limite: '2026-12-31',
        titular: 'DEMO CIU',
        clave: null,
        direccion: 'Calle Prueba 12',
        eventos: [],
        requisitos: [],
      },
    }),
  )
  const movimiento = (tipo: string, motivo: string | null, creado_en: string) => ({ tipo, de: null, a: 'Gema Gestora', por: 'Dora Directora', motivo, creado_en })
  await page.route(`**/api/v1/tramites/${FOLIO}/caso`, (r) =>
    r.fulfill({
      json: {
        asignado: 'Gema Gestora',
        mio: true,
        falta_aceptar: false,
        visitas: [],
        tipos_documento: [],
        devolucion: null,
        movimientos: [
          movimiento('devolver', 'Falta un demérito por esquina', '2026-12-09T15:00:00Z'),
          { ...movimiento('reenviar', null, '2026-12-09T16:00:00Z'), por: 'Gema Gestora' },
        ],
      },
    }),
  )
  await page.goto(`/personal/bandeja/${FOLIO}`)
  await expect(page.getByText('Dora Directora lo devolvió a Gema Gestora.')).toBeVisible()
  await expect(page.getByText('Motivo: Falta un demérito por esquina')).toBeVisible()
  await expect(page.getByText('Volvió a esperar la autorización del Director.')).toBeVisible()
})
