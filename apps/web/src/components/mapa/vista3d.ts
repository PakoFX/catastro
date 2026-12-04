import type maplibregl from 'maplibre-gl'
import type { ExpressionSpecification, FillExtrusionLayerSpecification, FilterSpecification } from 'maplibre-gl'

import { colorDeToken } from '@/lib/tema'

import type { Base } from './estilo'

/**
 * Vista 3D ilustrativa (RF-MAP-07, ADR-0009). Cada predio se levanta sobre su polígono con `niveles` × 3.2 m;
 * `categoria`, `niveles` y `variante` vienen del API (`cartografia.volumen_3d`). Solo se ve con la cámara
 * inclinada: desde arriba no aporta nada y el mapa queda como siempre.
 *
 * Plano: un bloque sólido del color de su categoría. Satelital: la fachada piso por piso, con geometría y no
 * con textura. MapLibre escala el patrón de las paredes con el zoom de cada tesela y, con la cámara inclinada,
 * cada tesela trae el suyo: las ventanas cambiaban de tamaño al acercar. Con franjas (muro, vidrio, losa) cada
 * piso mide siempre 3.2 m.
 */
export const INCLINACION_3D = 20 // grados
export const CATEGORIAS_3D = ['casa', 'edificio', 'comercio', 'industria', 'publico', 'escuela', 'obra'] as const
export const VARIANTES = [0, 1, 2, 3] as const
const ALTURA_NIVEL = 3.2 // m
const MAX_NIVELES = 12 // el más alto que da cartografia.volumen_3d

/**
 * Fachada de cada categoría, en metros desde el piso: [antepecho, dintel] es la franja de vidrio; arriba
 * del dintel va muro hasta el piso siguiente. Casa: ventana chica. Edificio: casi todo vidrio. Comercio: en
 * planta baja aparador de piso a toldo. Industria y obra: muro corrido, sin ventanas.
 */
const FACHADA: Record<string, [number, number]> = { casa: [1.1, 2.2], edificio: [0.4, 2.9], comercio: [1.0, 2.3], publico: [0.8, 2.8] }
const FACHADA_OTRA: [number, number] = [0.9, 2.6]
const APARADOR: [number, number] = [0.2, 2.2] // planta baja del comercio
const TOLDO = 3.0 // m: el toldo del comercio va del aparador a esta altura
/** Remate encima del último piso: teja en la casa, corona oscura en el edificio, letrero del color del negocio en el comercio, losa en lo demás. */
const REMATE: Record<string, number> = { casa: 0.9, edificio: 0.6, comercio: 1.0 }
const REMATE_OTRO = 0.3

/** `casa-2`: categoría y variante del predio. */
const claveVariante: ExpressionSpecification = ['concat', ['get', 'categoria'], '-', ['to-string', ['get', 'variante']]]
const categoria: ExpressionSpecification = ['get', 'categoria']
const niveles: ExpressionSpecification = ['coalesce', ['get', 'niveles'], 0]
const altura: ExpressionSpecification = ['*', niveles, ALTURA_NIVEL]
const sinVentanas: ExpressionSpecification = ['in', categoria, ['literal', ['industria', 'obra']]]
const esComercio: ExpressionSpecification = ['==', categoria, 'comercio']
/** La escuela no se levanta como bloque: lleva barda y salones (`capasEscuela`). */
const conNiveles = (k: number): ExpressionSpecification => ['all', ['>', niveles, k], ['!=', categoria, 'escuela']]
const BARDA = 2.4 // m
const VENTANA_SALON: [number, number] = [1.0, 2.3] // m desde el piso
const porCategoria = (valores: Record<string, number | string>, otro: number | string) =>
  ['match', categoria, ...Object.entries(valores).flat(), otro] as ExpressionSpecification

/** Antepecho (i = 0) o dintel (i = 1) del piso k, en metros desde el suelo. */
function franja(k: number, i: 0 | 1): ExpressionSpecification {
  const valores = Object.fromEntries(Object.entries(FACHADA).map(([c, f]) => [c, k * ALTURA_NIVEL + (k === 0 && c === 'comercio' ? APARADOR : f)[i]]))
  return porCategoria(valores, k * ALTURA_NIVEL + FACHADA_OTRA[i])
}
/** Hasta dónde llega lo del piso k (vidrio y, en la planta baja del comercio, el toldo): ahí empieza el muro siguiente. */
const finDelPiso = (k: number): ExpressionSpecification =>
  ['case', sinVentanas, (k + 1) * ALTURA_NIVEL, ...(k === 0 ? [esComercio, TOLDO] : []), franja(k, 1)] as ExpressionSpecification

type Capa = FillExtrusionLayerSpecification
type Pintura = NonNullable<Capa['paint']>

function capa(id: string, fuente: string, filtro: FilterSpecification, pintura: Pintura, capaFuente?: string, minzoom?: number): Capa {
  return {
    id,
    type: 'fill-extrusion',
    source: fuente,
    ...(capaFuente ? { 'source-layer': capaFuente } : {}),
    ...(minzoom === undefined ? {} : { minzoom }),
    filter: filtro,
    layout: { visibility: 'none' },
    paint: { 'fill-extrusion-opacity': 1, 'fill-extrusion-vertical-gradient': true, ...pintura },
  }
}

const idsSatelite = (id: string) => [
  ...Array.from({ length: MAX_NIVELES }, (_, k) => [`${id}-muro-${k}`, `${id}-vidrio-${k}`]).flat(),
  `${id}-toldo`,
  `${id}-techo`,
]

/**
 * Capas del volumen; nacen ocultas y las prende `activarVolumen` al inclinar. Sin niveles (baldío) no se
 * levanta. `id` es el bloque del plano; la fachada del satelital son `id-muro-k`, `id-vidrio-k`, `id-toldo`
 * e `id-techo`, sin encimarse (dos caras en el mismo lugar parpadean).
 */
export function capasVolumen(id: string, fuente: string, capaFuente?: string, minzoom?: number): Capa[] {
  const c = (sufijo: string, filtro: FilterSpecification, base: number | ExpressionSpecification, alto: number | ExpressionSpecification) =>
    capa(`${id}${sufijo}`, fuente, filtro, { 'fill-extrusion-base': base, 'fill-extrusion-height': alto }, capaFuente, minzoom)
  const capas = [c('', conNiveles(0), 0, altura)]
  for (let k = 0; k < MAX_NIVELES; k++) {
    const muroHasta: ExpressionSpecification = ['case', sinVentanas, (k + 1) * ALTURA_NIVEL, franja(k, 0)]
    capas.push(c(`-muro-${k}`, conNiveles(k), k === 0 ? 0 : finDelPiso(k - 1), muroHasta))
    capas.push(c(`-vidrio-${k}`, ['all', conNiveles(k), ['!', sinVentanas]], franja(k, 0), franja(k, 1)))
  }
  capas.push(c('-toldo', ['all', conNiveles(0), esComercio], APARADOR[1], TOLDO))
  // Del dintel del último piso al remate.
  const ultimoDintel = porCategoria(Object.fromEntries(Object.entries(FACHADA).map(([cat, f]) => [cat, f[1]])), FACHADA_OTRA[1])
  const techoDesde: ExpressionSpecification = ['case', sinVentanas, altura, ['all', esComercio, ['==', niveles, 1]], TOLDO, ['+', ['-', altura, ALTURA_NIVEL], ultimoDintel]]
  capas.push(c('-techo', conNiveles(0), techoDesde, ['+', altura, porCategoria(REMATE, REMATE_OTRO)]))
  return capas
}

/** Color de la variante de cada categoría (`--mapa-casa-2`); `respaldo` para lo que no tenga categoría. */
export function colorPorCategoria(respaldo: string): ExpressionSpecification {
  const pares = CATEGORIAS_3D.flatMap((c) => VARIANTES.flatMap((v) => [`${c}-${v}`, colorDeToken(`--mapa-${c}-${v}`)]))
  return ['match', claveVariante, ...pares, respaldo] as ExpressionSpecification
}

const fondos = new WeakMap<maplibregl.Map, Base>()

/** Prende el bloque (plano) o las franjas (satelital) si la cámara está inclinada; si no, nada. */
/**
 * Escuelas (capa `partes` de la tesela, `cartografia.partes_3d`): barda delgada en la orilla del lote y
 * salones sueltos adentro. Son `id-barda` e `id-salon`; se ven al inclinar, en plano y en satelital.
 */
export function capasEscuela(id: string, fuente: string, minzoom?: number): Capa[] {
  const parte = (p: string): ExpressionSpecification => ['==', ['get', 'parte'], p]
  const c = (sufijo: string, filtro: FilterSpecification, base: number | ExpressionSpecification, alto: number | ExpressionSpecification) =>
    capa(`${id}${sufijo}`, fuente, filtro, { 'fill-extrusion-base': base, 'fill-extrusion-height': alto }, 'partes', minzoom)
  const salon = parte('salon')
  const dosPisos: FilterSpecification = ['all', salon, ['>', niveles, 1]]
  const [antepecho, dintel] = VENTANA_SALON
  return [
    c('-barda', parte('barda'), 0, BARDA),
    // Salones de uno o dos pisos: muro, ventanas corridas, muro y lámina encima.
    c('-salon', salon, 0, antepecho),
    c('-salon-vidrio-0', salon, antepecho, dintel),
    c('-salon-muro-1', salon, dintel, ['case', ['>', niveles, 1], ALTURA_NIVEL + antepecho, ALTURA_NIVEL]),
    c('-salon-vidrio-1', dosPisos, ALTURA_NIVEL + antepecho, ALTURA_NIVEL + dintel),
    c('-salon-tope', dosPisos, ALTURA_NIVEL + dintel, 2 * ALTURA_NIVEL),
    c('-salon-techo', salon, altura, ['+', altura, 0.4]),
  ]
}
const idsEscuela = (id: string) => ['-barda', '-salon', '-salon-vidrio-0', '-salon-muro-1', '-salon-vidrio-1', '-salon-tope', '-salon-techo'].map((s) => `${id}${s}`)

function aplicar(m: maplibregl.Map, id: string) {
  const inclinado = m.getPitch() > INCLINACION_3D
  const satelite = fondos.get(m) === 'satelite'
  const ver = (c: string, si: boolean) => {
    if (m.getLayer(c)) m.setLayoutProperty(c, 'visibility', si ? 'visible' : 'none')
  }
  ver(id, inclinado && !satelite)
  for (const c of idsSatelite(id)) ver(c, inclinado && satelite)
  for (const c of idsEscuela(id)) ver(c, inclinado)
}

/** Prende o apaga el volumen según la inclinación. Regresa la función que deja de escuchar. */
export function activarVolumen(m: maplibregl.Map, id: string) {
  const alInclinar = () => aplicar(m, id)
  alInclinar()
  m.on('pitch', alInclinar)
  return () => {
    m.off('pitch', alInclinar)
  }
}

/** Colores del tema (cambian con el modo oscuro) y qué capas van según el fondo. */
export function pintarVolumen(m: maplibregl.Map, id: string, base: Base) {
  if (!m.getLayer(id)) return
  fondos.set(m, base)
  const t = colorDeToken
  const color = colorPorCategoria(t('--muted'))
  const muro: ExpressionSpecification = ['case', esComercio, t('--mapa-muro-comercio'), color]
  const vidrio = porCategoria({ edificio: t('--mapa-vidrio-edificio'), comercio: t('--mapa-aparador') }, t('--mapa-vidrio'))
  m.setPaintProperty(id, 'fill-extrusion-color', color)
  for (let k = 0; k < MAX_NIVELES; k++) {
    m.setPaintProperty(`${id}-muro-${k}`, 'fill-extrusion-color', muro)
    m.setPaintProperty(`${id}-vidrio-${k}`, 'fill-extrusion-color', vidrio)
  }
  m.setPaintProperty(`${id}-toldo`, 'fill-extrusion-color', color)
  if (m.getLayer(`${id}-barda`)) {
    const escuela = ['match', ['to-string', ['get', 'variante']], ...VARIANTES.flatMap((v) => [String(v), t(`--mapa-escuela-${v}`)]), t('--muted')]
    m.setPaintProperty(`${id}-barda`, 'fill-extrusion-color', t('--mapa-barda'))
    for (const s of ['-salon', '-salon-muro-1', '-salon-tope']) m.setPaintProperty(`${id}${s}`, 'fill-extrusion-color', escuela as ExpressionSpecification)
    for (const s of ['-salon-vidrio-0', '-salon-vidrio-1']) m.setPaintProperty(`${id}${s}`, 'fill-extrusion-color', t('--mapa-vidrio'))
    m.setPaintProperty(`${id}-salon-techo`, 'fill-extrusion-color', t('--mapa-lamina'))
  }
  m.setPaintProperty(`${id}-techo`, 'fill-extrusion-color', ['case', esComercio, color, porCategoria({ casa: t('--mapa-teja'), edificio: t('--mapa-remate') }, t('--mapa-techo'))])
  aplicar(m, id)
}
