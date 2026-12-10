import { expect, type Locator, type Page } from '@playwright/test'

/**
 * «Cero brincos» (skill catastro-frontend): toma la caja de cada elemento, corre la
 * transición y exige que ninguno se haya movido ni cambiado de tamaño (tolerancia 0.5 px).
 * Las cajas son relativas al documento: un scroll no cuenta como brinco.
 */
export async function sinBrincos(page: Page, elementos: Record<string, Locator>, transicion: () => Promise<void>) {
  const medir = async () => {
    const scrollY = await page.evaluate(() => window.scrollY)
    const cajas: Record<string, { x: number; y: number; width: number; height: number }> = {}
    for (const [nombre, l] of Object.entries(elementos)) {
      const c = await l.boundingBox()
      if (!c) throw new Error(`«${nombre}» no está en pantalla`)
      cajas[nombre] = { x: Math.round(c.x), y: Math.round(c.y + scrollY), width: Math.round(c.width), height: Math.round(c.height) }
    }
    return cajas
  }
  // La primera medida no debe caer a medio cambio de fuente (font-display: swap): eso no lo provoca la transición.
  await page.evaluate(async () => {
    await document.fonts.ready
  })
  const antes = await medir()
  await transicion()
  // #484: no se usa expect.poll. En teléfono, con el mapa dibujado por software, una sola medición puede tardar ~7 s
  // justo cuando el mapa se redibuja, y expect.poll cuenta sus 5 s con la medición adentro: fallaba sin que nada se
  // moviera («Timeout … waiting on the predicate»). Aquí el plazo corre entre mediciones, y si algo no regresa a su
  // lugar, el error dice qué elemento fue y de dónde a dónde.
  let ultima = await medir()
  for (const fin = Date.now() + 5_000; JSON.stringify(ultima) !== JSON.stringify(antes) && Date.now() < fin;) {
    await page.waitForTimeout(100)
    ultima = await medir()
  }
  const movidos = Object.keys(antes)
    .filter((nombre) => JSON.stringify(ultima[nombre]) !== JSON.stringify(antes[nombre]))
    .map((nombre) => `${nombre}: ${JSON.stringify(antes[nombre])} → ${JSON.stringify(ultima[nombre])}`)
  expect(movidos, 'el layout se movió').toEqual([])
}
