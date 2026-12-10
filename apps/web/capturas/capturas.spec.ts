import { createHmac } from 'node:crypto'
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

// Capturas del README (`make capturas`): corren contra la app local de verdad (API en :8080 y web en :5173,
// con `make all`), no contra el API simulado de las e2e. Escriben en docs/capturas/.
// El Gestor demo enrola su TOTP la primera vez; el secreto queda en capturas/.totp-ges (ignorado por git).

const SALIDA = '../../docs/capturas'
const CONTRASENA = process.env.DEMO_CONTRASENA ?? 'demo-catastro-2026'
const SECRETO_GES = 'capturas/.totp-ges'

function base32(s: string): Buffer {
  const abc = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
  let bits = ''
  for (const c of s.replace(/[\s=]/g, '').toUpperCase()) bits += abc.indexOf(c).toString(2).padStart(5, '0')
  const bytes = bits.match(/.{8}/g) ?? []
  return Buffer.from(bytes.map((b) => parseInt(b, 2)))
}

function codigoTotp(secreto: string): string {
  const contador = Buffer.alloc(8)
  contador.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000)))
  const h = createHmac('sha1', base32(secreto)).update(contador).digest()
  const o = h[h.length - 1] & 15
  return String((h.readUInt32BE(o) & 0x7fffffff) % 1_000_000).padStart(6, '0')
}

async function entrar(api: APIRequestContext, usuario: string) {
  const r = await api.post('/api/v1/sesiones', { data: { correo: `${usuario}@demo.catastro.example`, contrasena: CONTRASENA } })
  expect(r.status(), `no entra ${usuario}; ¿corriste make demo?`).toBe(204)
}

async function entrarGestor(api: APIRequestContext) {
  await entrar(api, 'ges')
  const alta = await api.post('/api/v1/sesiones/actual/totp')
  if (alta.status() === 200) {
    const { secreto } = (await alta.json()) as { secreto: string }
    const r = await api.put('/api/v1/sesiones/actual/totp', { data: { secreto, codigo: codigoTotp(secreto) } })
    expect(r.status()).toBe(204)
    writeFileSync(SECRETO_GES, secreto)
    return
  }
  if (!existsSync(SECRETO_GES)) throw new Error('El Gestor demo ya tiene TOTP de otra app: reinícialo como adm@ o pon su secreto en capturas/.totp-ges')
  const r = await api.post('/api/v1/sesiones/actual/segundo-factor', { data: { codigo: codigoTotp(readFileSync(SECRETO_GES, 'utf8').trim()) } })
  expect(r.status()).toBe(204)
}

async function capturar(page: Page, nombre: string) {
  await page.waitForLoadState('networkidle')
  await page.waitForTimeout(2500) // el mapa termina de pintar teselas y edificios
  await page.screenshot({ path: `${SALIDA}/${nombre}.jpg`, type: 'jpeg', quality: 80 })
}

test.use({ viewport: { width: 1440, height: 900 }, colorScheme: 'light', locale: 'es-MX' })
test.describe.configure({ mode: 'serial' })
test.setTimeout(120_000)

test('portada', async ({ page }) => {
  await page.goto('/')
  await capturar(page, '01-portada')
})

test('mis predios del ciudadano', async ({ page }) => {
  await entrar(page.request, 'ciu')
  await page.goto('/mis-predios')
  await expect(page.locator('.maplibregl-canvas')).toBeVisible()
  await capturar(page, '02-mis-predios')
})

// El 3D se toma en el visor del personal: los predios del ciudadano demo son baldíos y no tienen volumen.
// CAPTURA_3D_BUSCAR (clave, calle o titular de un predio con edificio) acerca la cámara; sin él, la vista inicial.
test('vista 3D en el visor', async ({ page }) => {
  await entrarGestor(page.request)
  await page.goto('/personal/visor-catastral')
  await expect(page.locator('.maplibregl-canvas')).toBeVisible()
  await page.waitForLoadState('networkidle')
  // Primero el fondo y la inclinación: cambiar de fondo regresa la cámara a la vista inicial.
  await page.getByRole('button', { name: 'Satelital' }).click()
  await page.getByRole('button', { name: '3D' }).click()
  await page.waitForLoadState('networkidle')
  const buscar = process.env.CAPTURA_3D_BUSCAR
  if (buscar) {
    await page.getByPlaceholder(/Clave, titular/).fill(buscar)
    await page.getByRole('button', { name: 'Buscar' }).click()
    await page.getByText(/^Resultados \(/).locator('xpath=..').getByRole('button').first().click()
    await page.waitForLoadState('networkidle')
  }
  await page.waitForTimeout(4000) // la cámara termina de acercarse y se pintan los edificios
  await capturar(page, '03-vista-3d')
})

test('visor del personal', async ({ page }) => {
  await entrarGestor(page.request)
  await page.goto('/personal/visor-catastral')
  await expect(page.locator('.maplibregl-canvas')).toBeVisible()
  await capturar(page, '04-visor-municipal')
})
