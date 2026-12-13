import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

// #768: el Administrador ve los intentos de inicio de sesión, las ráfagas de la última hora y los últimos accesos de una
// cuenta. API simulada.
const ANA = { id: 7, correo: 'ana@correo.mx' }

const intentos = [
  { id: 5, fecha: '2026-12-11T18:05:00Z', usuario: ANA, ip: '203.0.113.7', agente: 'Mozilla/5.0 (X11; Linux x86_64)', exito: false, motivo: 'bloqueada' },
  { id: 4, fecha: '2026-12-11T18:04:00Z', usuario: ANA, ip: '203.0.113.7', agente: 'Mozilla/5.0 (X11; Linux x86_64)', exito: false, motivo: 'se_bloqueo' },
  { id: 3, fecha: '2026-12-11T18:03:00Z', usuario: null, ip: '203.0.113.7', agente: null, exito: false, motivo: 'inexistente' },
  { id: 2, fecha: '2026-12-11T17:00:00Z', usuario: ANA, ip: '198.51.100.20', agente: 'Mozilla/5.0 (iPhone)', exito: true, motivo: null },
]

async function sesionAdm(page: Page) {
  await page.route('**/api/v1/sesiones/actual', (r) =>
    r.fulfill({ json: { rol: 'ADM', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['usuario:administrar:todos', 'bitacora:leer:todos'] } }),
  )
}

async function auditar(page: Page) {
  const auditoria = await new AxeBuilder({ page }).include('main').withTags(['wcag2a', 'wcag2aa']).analyze()
  expect(auditoria.violations.map(({ id, nodes }) => [id, nodes.map(({ target }) => target)])).toEqual([])
}

test('#768 · la bitácora muestra los intentos de acceso, las ráfagas y filtra por IP', async ({ page }) => {
  await sesionAdm(page)
  const pedidos: URLSearchParams[] = []
  await page.route('**/api/v1/accesos**', (r) => {
    const url = new URL(r.request().url())
    if (url.pathname.endsWith('/sospechosos')) {
      return r.fulfill({
        json: {
          elementos: [
            { usuario: ANA, ip: null, fallos: 12, primero: '2026-12-11T17:30:00Z', ultimo: '2026-12-11T18:05:00Z' },
            { usuario: null, ip: '203.0.113.7', fallos: 15, primero: '2026-12-11T17:20:00Z', ultimo: '2026-12-11T18:05:00Z' },
          ],
          total: 2,
        },
      })
    }
    pedidos.push(url.searchParams)
    const ip = url.searchParams.get('ip')
    const exito = url.searchParams.get('exito')
    const elementos = intentos.filter((i) => (!ip || i.ip === ip) && (exito === null || String(i.exito) === exito))
    return r.fulfill({ json: { elementos, total: elementos.length } })
  })

  await page.goto('/personal/bitacora?vista=accesos')
  const rafagas = page.getByRole('region', { name: 'Ráfagas de intentos fallidos en la última hora' })
  await expect(rafagas.getByText(ANA.correo)).toBeVisible()
  await expect(rafagas.getByText('IP 203.0.113.7')).toBeVisible()
  await expect(rafagas.getByRole('link', { name: 'Abrir la cuenta para bloquearla' })).toHaveAttribute('href', `/personal/usuarios/${ANA.id}`)

  const tabla = page.getByRole('table', { name: 'Intentos de inicio de sesión' })
  await expect(tabla.getByRole('row')).toHaveCount(5)
  await expect(tabla.getByRole('row').filter({ hasText: 'Durante el bloqueo' })).toContainText(ANA.correo)
  // RF-CTA-06: el intento que bloqueó la cuenta se distingue de los demás fallos.
  await expect(tabla.getByRole('row').filter({ hasText: 'Se bloqueó la cuenta' })).toContainText(ANA.correo)
  await expect(tabla.getByRole('row').filter({ hasText: 'Sin cuenta' }).getByText('Sin cuenta').first()).toBeVisible()
  await expect(tabla.getByRole('row').filter({ hasText: 'Entró' })).toContainText('198.51.100.20')
  await auditar(page)

  // Con la IP se ven solo sus intentos.
  await page.getByLabel('IP').fill('198.51.100.20')
  await page.getByLabel('IP').press('Enter')
  await expect(page).toHaveURL(/ip=198\.51\.100\.20/)
  await expect(tabla.getByRole('row')).toHaveCount(2)
  expect(pedidos.at(-1)?.get('ip')).toBe('198.51.100.20')
})

test('#768 · la ficha de la cuenta muestra sus últimos accesos y avisa si fallaron muchos', async ({ page }) => {
  await sesionAdm(page)
  await page.route('**/api/v1/roles', (r) => r.fulfill({ json: { elementos: [] } }))
  await page.route(`**/api/v1/usuarios/${ANA.id}**`, (r) => {
    if (new URL(r.request().url()).pathname.endsWith('/correos')) return r.fulfill({ json: { correos: [], enlaces: [] } })
    return r.fulfill({
      json: {
        usuario: {
          correo: ANA.correo, creado_en: '2026-12-01T10:00:00Z', estado: 'activo', id: ANA.id, nombre: 'Ana Pérez',
          rol: { clave: 'CIU', nombre: 'Ciudadano' }, tiene_totp: false, tiene_efirma: false, ultimo_acceso: null,
        },
        celular_verificado: true, correo_verificado: true, intentos_fallidos: 0, sesiones_activas: 0, permisos: [],
        bloqueado_hasta: '2026-12-11T18:19:00Z',
      },
    })
  })
  const fallidos = Array.from({ length: 6 }, (_, i) => ({ ...intentos[1], id: 20 + i }))
  await page.route('**/api/v1/accesos?**', (r) => {
    expect(new URL(r.request().url()).searchParams.get('usuario')).toBe(String(ANA.id))
    return r.fulfill({ json: { elementos: [...fallidos, intentos[3]], total: 14 } })
  })

  await page.goto(`/personal/usuarios/${ANA.id}`)
  const tabla = page.getByRole('table', { name: 'Últimos intentos de inicio de sesión' })
  await expect(tabla.getByRole('row')).toHaveCount(8)
  await expect(page.getByRole('status').filter({ hasText: '6 de los últimos 10 intentos fallaron' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Ver los 14 intentos en la bitácora' })).toHaveAttribute('href', /vista=accesos/)
  await expect(page.getByRole('button', { name: 'Bloquear cuenta' })).toBeVisible()
  await auditar(page)
})
