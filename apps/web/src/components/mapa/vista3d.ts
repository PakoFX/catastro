import type maplibregl from 'maplibre-gl'
import type { ExpressionSpecification, FillExtrusionLayerSpecification } from 'maplibre-gl'

import { colorDeToken } from '@/lib/tema'

import type { Base } from './estilo'
import { CATEGORIAS_3D, cargarTexturas, VARIANTES } from './texturas3d'

/**
 * Vista 3D ilustrativa (RF-MAP-07, ADR-0009). Cada predio se levanta sobre su polígono con `niveles` × 3.2 m;
 * `categoria`, `niveles` y `variante` vienen del API (`cartografia.volumen_3d`). Solo se ve con la cámara
 * inclinada: desde arriba no aporta nada y el mapa queda como siempre.
 */
export const INCLINACION_3D = 20 // grados
const ALTURA_NIVEL = 3.2 // m

/** `casa-2`: categoría y variante del predio. */
const claveVariante: ExpressionSpecification = ['concat', ['get', 'categoria'], '-', ['to-string', ['get', 'variante']]]

/** Capa de volúmenes. Nace oculta: la prende `activarVolumen` al inclinar. Sin niveles (baldío) no se levanta. */
export function capaVolumen(id: string, fuente: string, capaFuente?: string, minzoom?: number): FillExtrusionLayerSpecification {
  return {
    id,
    type: 'fill-extrusion',
    source: fuente,
    ...(capaFuente ? { 'source-layer': capaFuente } : {}),
    ...(minzoom === undefined ? {} : { minzoom }),
    filter: ['>', ['coalesce', ['get', 'niveles'], 0], 0],
    layout: { visibility: 'none' },
    paint: {
      'fill-extrusion-height': ['*', ['coalesce', ['get', 'niveles'], 0], ALTURA_NIVEL],
      'fill-extrusion-base': 0,
      'fill-extrusion-opacity': 0.95,
      'fill-extrusion-vertical-gradient': true,
    },
  }
}

/** Color de la variante de cada categoría (`--mapa-casa-2`); `respaldo` para lo que no tenga categoría. */
export function colorPorCategoria(respaldo: string): ExpressionSpecification {
  const pares = CATEGORIAS_3D.flatMap((c) => VARIANTES.flatMap((v) => [`${c}-${v}`, colorDeToken(`--mapa-${c}-${v}`)]))
  return ['match', claveVariante, ...pares, respaldo] as ExpressionSpecification
}

/** Carga las texturas y prende o apaga la capa según la inclinación. Regresa la función que deja de escuchar. */
export function activarVolumen(m: maplibregl.Map, id: string) {
  cargarTexturas(m)
  const ver = () => m.setLayoutProperty(id, 'visibility', m.getPitch() > INCLINACION_3D ? 'visible' : 'none')
  ver()
  m.on('pitch', ver)
  return () => {
    m.off('pitch', ver)
  }
}

/** Plano: bloques de color por categoría. Satelital: textura de fachada por categoría y variante. */
export function pintarVolumen(m: maplibregl.Map, id: string, base: Base) {
  if (!m.getLayer(id)) return
  if (base === 'satelite') {
    m.setPaintProperty(id, 'fill-extrusion-pattern', ['concat', 'tex-', claveVariante])
  } else {
    m.setPaintProperty(id, 'fill-extrusion-pattern', undefined)
    m.setPaintProperty(id, 'fill-extrusion-color', colorPorCategoria(colorDeToken('--muted')))
  }
}
