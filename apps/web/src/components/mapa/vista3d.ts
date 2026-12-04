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
export const CATEGORIAS_3D = ['casa', 'edificio', 'comercio', 'industria', 'publico', 'obra'] as const
export const VARIANTES = [0, 1, 2, 3] as const
const ALTURA_NIVEL = 3.2 // m
const MAX_NIVELES = 12 // el más alto que da cartografia.volumen_3d
const ANTEPECHO = 0.9 // m de muro bajo la ventana
const DINTEL = 2.6 // m: arriba de esto, muro y losa hasta el piso siguiente
const TECHO = 0.3 // m de losa encima

/** `casa-2`: categoría y variante del predio. */
const claveVariante: ExpressionSpecification = ['concat', ['get', 'categoria'], '-', ['to-string', ['get', 'variante']]]
const niveles: ExpressionSpecification = ['coalesce', ['get', 'niveles'], 0]
const altura: ExpressionSpecification = ['*', niveles, ALTURA_NIVEL]
/** Industria y obra no llevan ventanas: su muro es corrido. */
const sinVentanas: ExpressionSpecification = ['in', ['get', 'categoria'], ['literal', ['industria', 'obra']]]
const conNiveles = (k: number): ExpressionSpecification => ['>', niveles, k]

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
  `${id}-techo`,
]

/**
 * Capas del volumen; nacen ocultas y las prende `activarVolumen` al inclinar. Sin niveles (baldío) no se
 * levanta. `id` es el bloque del plano; las franjas del satelital son `id-muro-k`, `id-vidrio-k` y `id-techo`.
 */
export function capasVolumen(id: string, fuente: string, capaFuente?: string, minzoom?: number): Capa[] {
  const capas = [capa(id, fuente, conNiveles(0), { 'fill-extrusion-base': 0, 'fill-extrusion-height': altura }, capaFuente, minzoom)]
  for (let k = 0; k < MAX_NIVELES; k++) {
    const piso = k * ALTURA_NIVEL
    // Muro: del dintel del piso de abajo (o del suelo) al antepecho; corrido en industria y obra.
    const muroDesde = k === 0 ? 0 : piso - (ALTURA_NIVEL - DINTEL)
    const muroHasta: ExpressionSpecification = ['case', sinVentanas, piso + ALTURA_NIVEL, piso + ANTEPECHO]
    capas.push(capa(`${id}-muro-${k}`, fuente, conNiveles(k), { 'fill-extrusion-base': muroDesde, 'fill-extrusion-height': muroHasta }, capaFuente, minzoom))
    const conVentanas: FilterSpecification = ['all', conNiveles(k), ['!', sinVentanas]]
    capas.push(capa(`${id}-vidrio-${k}`, fuente, conVentanas, { 'fill-extrusion-base': piso + ANTEPECHO, 'fill-extrusion-height': piso + DINTEL }, capaFuente, minzoom))
  }
  // Dintel del piso más alto y losa del techo.
  const techoDesde: ExpressionSpecification = ['case', sinVentanas, altura, ['-', altura, ALTURA_NIVEL - DINTEL]]
  capas.push(capa(`${id}-techo`, fuente, conNiveles(0), { 'fill-extrusion-base': techoDesde, 'fill-extrusion-height': ['+', altura, TECHO] }, capaFuente, minzoom))
  return capas
}

/** Color de la variante de cada categoría (`--mapa-casa-2`); `respaldo` para lo que no tenga categoría. */
export function colorPorCategoria(respaldo: string): ExpressionSpecification {
  const pares = CATEGORIAS_3D.flatMap((c) => VARIANTES.flatMap((v) => [`${c}-${v}`, colorDeToken(`--mapa-${c}-${v}`)]))
  return ['match', claveVariante, ...pares, respaldo] as ExpressionSpecification
}

const fondos = new WeakMap<maplibregl.Map, Base>()

/** Prende el bloque (plano) o las franjas (satelital) si la cámara está inclinada; si no, nada. */
function aplicar(m: maplibregl.Map, id: string) {
  const inclinado = m.getPitch() > INCLINACION_3D
  const satelite = fondos.get(m) === 'satelite'
  const ver = (c: string, si: boolean) => {
    if (m.getLayer(c)) m.setLayoutProperty(c, 'visibility', si ? 'visible' : 'none')
  }
  ver(id, inclinado && !satelite)
  for (const c of idsSatelite(id)) ver(c, inclinado && satelite)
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
  const color = colorPorCategoria(colorDeToken('--muted'))
  m.setPaintProperty(id, 'fill-extrusion-color', color)
  for (let k = 0; k < MAX_NIVELES; k++) {
    m.setPaintProperty(`${id}-muro-${k}`, 'fill-extrusion-color', color)
    m.setPaintProperty(`${id}-vidrio-${k}`, 'fill-extrusion-color', colorDeToken('--mapa-vidrio'))
  }
  m.setPaintProperty(`${id}-techo`, 'fill-extrusion-color', colorDeToken('--mapa-techo'))
  aplicar(m, id)
}
