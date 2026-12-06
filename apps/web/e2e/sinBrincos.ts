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
  await expect.poll(medir, { message: 'el layout se movió' }).toEqual(antes)
}
