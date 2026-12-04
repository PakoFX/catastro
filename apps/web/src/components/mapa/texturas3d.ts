import type maplibregl from 'maplibre-gl'

import { colorDeToken } from '@/lib/tema'

/**
 * Texturas de fachada para la vista 3D en satelital (RF-MAP-07, ADR-0009). Se dibujan en un canvas, no se
 * descargan: una por categoría y variante (`tex-casa-2`), con el color de la variante (`--mapa-casa-2`).
 */
export const CATEGORIAS_3D = ['casa', 'edificio', 'comercio', 'industria', 'publico', 'obra'] as const
export type Categoria3D = (typeof CATEGORIAS_3D)[number]
export const VARIANTES = [0, 1, 2, 3] as const

const LADO = 64 // px del canvas; con pixelRatio 2 se pinta como 32 px en pantalla

type Rgb = [number, number, number]
const rgb = ([r, g, b]: Rgb) => `rgb(${r}, ${g}, ${b})`
/** Aclara (f > 0) u oscurece (f < 0) un color, de -1 a 1. */
const tono = ([r, g, b]: Rgb, f: number): Rgb =>
  [r, g, b].map((c) => Math.round(f >= 0 ? c + (255 - c) * f : c * (1 + f))) as Rgb
const VIDRIO: Rgb = [93, 127, 163]

function aRgb(token: string): Rgb {
  const [r = 128, g = 128, b = 128] = colorDeToken(token).match(/\d+/g)?.map(Number) ?? []
  return [r, g, b]
}

type Pincel = CanvasRenderingContext2D
const caja = (c: Pincel, color: Rgb, x: number, y: number, w: number, h: number) => {
  c.fillStyle = rgb(color)
  c.fillRect(x, y, w, h)
}
/** Ventana con marco claro y un reflejo. */
const ventana = (c: Pincel, x: number, y: number, w: number, h: number, vidrio: Rgb = VIDRIO) => {
  caja(c, [245, 245, 240], x - 1, y - 1, w + 2, h + 2)
  caja(c, vidrio, x, y, w, h)
  caja(c, tono(vidrio, 0.35), x, y, Math.max(2, w / 3), h)
}

const DIBUJOS: Record<Categoria3D, (c: Pincel, base: Rgb) => void> = {
  casa(c, base) {
    caja(c, base, 0, 0, LADO, LADO)
    caja(c, tono(base, -0.25), 0, 56, LADO, 8) // zócalo
    ventana(c, 8, 14, 16, 18)
    ventana(c, 40, 14, 16, 18)
    caja(c, tono(base, -0.55), 27, 36, 10, 20) // puerta
  },
  edificio(c, base) {
    caja(c, base, 0, 0, LADO, LADO)
    for (const y of [6, 27, 48]) for (const x of [5, 26, 47]) ventana(c, x, y, 12, 11)
    caja(c, tono(base, -0.2), 0, 0, LADO, 2) // losa entre pisos
  },
  comercio(c, base) {
    caja(c, tono(base, -0.15), 0, 0, LADO, 18) // anuncio
    caja(c, [250, 250, 245], 6, 6, 52, 6)
    for (let x = 0; x < LADO; x += 8) caja(c, x % 16 === 0 ? base : [250, 250, 245], x, 18, 8, 8) // toldo
    ventana(c, 3, 30, 58, 30, [120, 160, 190]) // aparador
  },
  industria(c, base) {
    for (let x = 0; x < LADO; x += 4) caja(c, x % 8 === 0 ? base : tono(base, -0.18), x, 0, 4, LADO) // lámina
    caja(c, tono(base, -0.35), 0, 0, LADO, 6)
    caja(c, tono(base, 0.25), 20, 34, 24, 30) // cortina
  },
  publico(c, base) {
    caja(c, base, 0, 0, LADO, LADO)
    caja(c, tono(base, -0.2), 0, 0, LADO, 8) // cornisa
    for (const x of [6, 38]) caja(c, tono(base, 0.4), x, 8, 8, 56) // columnas
    ventana(c, 18, 18, 14, 30, tono(VIDRIO, -0.2))
    ventana(c, 50, 18, 10, 30, tono(VIDRIO, -0.2))
  },
  obra(c, base) {
    caja(c, base, 0, 0, LADO, LADO)
    for (let y = 0; y < LADO; y += 16) for (let x = (y / 16) % 2 ? 0 : -8; x < LADO; x += 16) caja(c, tono(base, -0.12), x + 1, y + 1, 14, 14) // block
    c.strokeStyle = rgb([230, 126, 34]) // andamio
    c.lineWidth = 3
    c.beginPath()
    c.moveTo(0, LADO)
    c.lineTo(LADO, 0)
    c.moveTo(0, 0)
    c.lineTo(LADO, LADO)
    c.stroke()
  },
}

/** Registra en el mapa las 24 texturas (6 categorías × 4 variantes). Se puede llamar más de una vez. */
export function cargarTexturas(m: maplibregl.Map) {
  const lienzo = document.createElement('canvas')
  lienzo.width = lienzo.height = LADO
  const c = lienzo.getContext('2d', { willReadFrequently: true })
  if (!c) return
  for (const categoria of CATEGORIAS_3D) {
    for (const v of VARIANTES) {
      const id = `tex-${categoria}-${v}`
      if (m.hasImage(id)) continue
      c.clearRect(0, 0, LADO, LADO)
      DIBUJOS[categoria](c, aRgb(`--mapa-${categoria}-${v}`))
      m.addImage(id, c.getImageData(0, 0, LADO, LADO), { pixelRatio: 2 })
    }
  }
}
