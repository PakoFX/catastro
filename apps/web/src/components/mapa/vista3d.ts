import type maplibregl from 'maplibre-gl'
import type { ExpressionSpecification, FillExtrusionLayerSpecification, PointLike } from 'maplibre-gl'

import { colorDeToken } from '@/lib/tema'

import { FUENTE_PREDIOS, ZOOM_3D, type Base } from './estilo'

export const INCLINACION_3D = 20 // grados
const CATEGORIAS = ['casa', 'edificio', 'comercio', 'industria', 'publico', 'escuela', 'obra']
const VARIANTES = [0, 1, 2, 3]
const MATERIALES = ['vidrio', 'aparador', 'puerta', 'barda', 'patio', 'cancha', 'losa', 'lamina', 'tinaco', 'estacionamiento', 'calle-interna']

const categoria: ExpressionSpecification = ['get', 'categoria']
const claveVariante: ExpressionSpecification = ['concat', categoria, '-', ['to-string', ['get', 'variante']]]
const base: ExpressionSpecification = ['number', ['get', 'base'], 0]
const alto: ExpressionSpecification = ['number', ['get', 'alto'], 0]

function capaVolumen(id: keyof typeof ZOOM_3D): FillExtrusionLayerSpecification {
  return {
    id,
    type: 'fill-extrusion',
    source: FUENTE_PREDIOS,
    'source-layer': id,
    minzoom: ZOOM_3D[id],
    filter: ['>', alto, base],
    layout: { visibility: 'none' },
    paint: {
      'fill-extrusion-base': base,
      'fill-extrusion-height': alto,
      'fill-extrusion-opacity': 1,
      'fill-extrusion-vertical-gradient': true,
    },
  }
}

export const capasVolumen = [capaVolumen('cuerpos'), capaVolumen('partes')]

/** Color sólido de cada variante, compartido por lotes y fachadas. */
export function colorPorCategoria(respaldo: string): ExpressionSpecification {
  const pares = CATEGORIAS.flatMap((c) => VARIANTES.map((v) => [`${c}-${v}`, colorDeToken(`--mapa-${c}-${v}`)]))
  return ['match', claveVariante, ...pares.flat(), respaldo] as ExpressionSpecification
}

/**
 * Predio bajo el puntero. Con el mapa inclinado, detrás de un edificio queda el lote plano de otro predio y también
 * cae bajo el puntero: primero se preguntan los volúmenes 3D visibles (MapLibre los detecta con su altura, el más
 * cercano primero) y solo si no hay ninguno, la capa plana `plana`, cuyo uuid viene en `propiedad`.
 */
export function predioEnPunto(m: maplibregl.Map, punto: PointLike, plana: string, propiedad: string): string | undefined {
  const volumenes = capasVolumen.map(({ id }) => id).filter((id) => m.getLayer(id) && m.getLayoutProperty(id, 'visibility') === 'visible')
  for (const f of volumenes.length > 0 ? m.queryRenderedFeatures(punto, { layers: volumenes }) : []) {
    if (typeof f.properties?.id === 'string') return f.properties.id
  }
  if (!m.getLayer(plana)) return undefined
  const valor = m.queryRenderedFeatures(punto, { layers: [plana] })[0]?.properties?.[propiedad]
  return typeof valor === 'string' ? valor : undefined
}

export function activarVolumen(m: maplibregl.Map, fondo: Base, habilitado = true) {
  const alInclinar = () => {
    const inclinado = habilitado && m.getPitch() > INCLINACION_3D
    for (const { id } of capasVolumen) {
      const visible = inclinado && (id === 'cuerpos' || fondo === 'satelite') ? 'visible' : 'none'
      if (m.getLayer(id) && m.getLayoutProperty(id, 'visibility') !== visible) {
        m.setLayoutProperty(id, 'visibility', visible)
      }
    }
  }
  alInclinar()
  m.on('pitch', alInclinar)
  return () => {
    m.off('pitch', alInclinar)
  }
}

export function pintarVolumen(m: maplibregl.Map) {
  const respaldo = colorDeToken('--muted')
  const coloresPlano = CATEGORIAS.flatMap((c) => [c, colorDeToken(`--mapa-${c}-0`)])
  m.setPaintProperty('cuerpos', 'fill-extrusion-color', ['match', categoria, ...coloresPlano, respaldo])

  const color = colorPorCategoria(respaldo)
  const material: ExpressionSpecification = ['get', 'material']
  const pares = MATERIALES.flatMap((nombre) => [nombre, colorDeToken(`--mapa-${nombre}`)])
  const toldo: ExpressionSpecification = ['match', ['get', 'variante'],
    1, colorDeToken('--mapa-toldo-1'), 2, colorDeToken('--mapa-toldo-2'), 3, colorDeToken('--mapa-toldo-3'),
    colorDeToken('--mapa-toldo-0')]
  const cubiertaEscuela: ExpressionSpecification = ['all', ['==', categoria, 'escuela'], ['==', material, 'lamina']]
  const muro: ExpressionSpecification = ['case', ['==', categoria, 'comercio'], colorDeToken('--mapa-muro-comercio'), color]
  m.setPaintProperty('partes', 'fill-extrusion-color', [
    'case', cubiertaEscuela, colorDeToken('--mapa-escuela-cubierta'),
    ['match', material, 'toldo', toldo, 'letrero', color, ...pares, muro],
  ])
}
