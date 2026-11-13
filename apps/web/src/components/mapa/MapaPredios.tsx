import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type GeoJSONSource, type GeoJSONSourceSpecification, type LngLatBoundsLike, type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { entorno } from '@/lib/entorno'
import type { ColeccionPrediosOutput } from '@/lib/api/modelos'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'

// Centro de Coatzacoalcos (datos sintéticos, ERS §9). Sin predios, el mapa abre aquí.
export const CENTRO: [number, number] = [-94.45, 18.14]
export const martin = (capa: string) => new URL(`${entorno.VITE_MARTIN_URL}/${capa}/{z}/{x}/{y}`, location.origin).href.replace(/%7B/g, '{').replace(/%7D/g, '}')

// Plano = cartografía propia (Martin) sobre un fondo liso: sin llaves de terceros y sin calles reales
// que contradigan a las sintéticas. Satelital = Esri World Imagery (público, solo referencia visual).
export const ESTILO: StyleSpecification = {
  version: 8,
  glyphs: 'https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf',
  sources: {
    satelite: {
      type: 'raster',
      tileSize: 256,
      tiles: ['https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}'],
      attribution: '© Esri',
    },
    manzanas: { type: 'vector', tiles: [martin('manzanas')], minzoom: 12, maxzoom: 20 },
    calles: { type: 'vector', tiles: [martin('calles')], minzoom: 12, maxzoom: 20 },
    predios: { type: 'geojson', data: { type: 'FeatureCollection', features: [] } },
  },
  layers: [
    { id: 'fondo', type: 'background' },
    { id: 'satelite', type: 'raster', source: 'satelite', layout: { visibility: 'none' } },
    { id: 'manzanas-relleno', type: 'fill', source: 'manzanas', 'source-layer': 'manzanas' },
    { id: 'manzanas', type: 'line', source: 'manzanas', 'source-layer': 'manzanas', paint: { 'line-width': 1 } },
    {
      id: 'calles',
      type: 'symbol',
      source: 'calles',
      'source-layer': 'calles',
      minzoom: 15,
      layout: { 'symbol-placement': 'line', 'text-field': ['get', 'nombre'], 'text-font': ['Open Sans Semibold'], 'text-size': 12 },
      paint: { 'text-halo-width': 1.5 },
    },
    { id: 'predios', type: 'fill', source: 'predios', paint: { 'fill-opacity': 0.35 } },
    { id: 'predios-borde', type: 'line', source: 'predios', paint: { 'line-width': 2 } },
    { id: 'seleccion', type: 'line', source: 'predios', filter: ['==', ['get', 'uuid'], ''], paint: { 'line-width': 4 } },
  ],
}

type Base = 'plano' | 'satelite'
type Capas = { manzanas: boolean; calles: boolean }

/** Mapa de predios propios (GeoJSON chico). Clic en un predio = `onSeleccionar(uuid)`. */
export function MapaPredios({
  predios,
  seleccionado,
  onSeleccionar,
  className,
}: {
  predios?: ColeccionPrediosOutput
  seleccionado?: string
  onSeleccionar: (uuid: string) => void
  className?: string
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [base, setBase] = useState<Base>('plano')
  const [capas, setCapas] = useState<Capas>({ manzanas: true, calles: true })
  const oscuro = useTemaOscuro()
  const alSeleccionar = useRef(onSeleccionar)
  alSeleccionar.current = onSeleccionar

  useEffect(() => {
    const m = new maplibregl.Map({ container: nodo.current!, style: ESTILO, center: CENTRO, zoom: 14, attributionControl: { compact: true } })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    m.on('click', 'predios', (e) => {
      const uuid = e.features?.[0]?.properties.uuid
      if (typeof uuid === 'string') alSeleccionar.current(uuid)
    })
    m.on('mouseenter', 'predios', () => (m.getCanvas().style.cursor = 'pointer'))
    m.on('mouseleave', 'predios', () => (m.getCanvas().style.cursor = ''))
    m.on('load', () => setMapa(m))
    return () => m.remove()
  }, [])

  // Fondo y colores siguen al tema (los tokens de theme.css, no hex sueltos).
  useEffect(() => {
    if (!mapa) return
    const ver = (id: string, si: boolean) => mapa.setLayoutProperty(id, 'visibility', si ? 'visible' : 'none')
    const plano = base === 'plano'
    ver('satelite', !plano)
    ver('manzanas-relleno', plano)
    ver('manzanas', capas.manzanas)
    ver('calles', capas.calles)
    const primario = colorDeToken('--primary')
    mapa.setPaintProperty('fondo', 'background-color', colorDeToken('--background'))
    mapa.setPaintProperty('manzanas-relleno', 'fill-color', colorDeToken('--muted'))
    mapa.setPaintProperty('manzanas', 'line-color', colorDeToken(plano ? '--border' : '--background'))
    mapa.setPaintProperty('calles', 'text-color', colorDeToken('--foreground'))
    mapa.setPaintProperty('calles', 'text-halo-color', colorDeToken('--background'))
    mapa.setPaintProperty('predios', 'fill-color', primario)
    mapa.setPaintProperty('predios-borde', 'line-color', primario)
    mapa.setPaintProperty('seleccion', 'line-color', colorDeToken('--progress'))
  }, [mapa, base, capas, oscuro])

  useEffect(() => {
    if (!mapa || !predios) return
    const features = predios.features.map((f) => ({ ...f, properties: { ...f.properties, uuid: f.id } }))
    ;(mapa.getSource('predios') as GeoJSONSource).setData({ type: 'FeatureCollection', features } as unknown as GeoJSONSourceSpecification['data'])
    if (predios.bbox) mapa.fitBounds(predios.bbox as LngLatBoundsLike, { padding: 60, maxZoom: 18, duration: 0 })
  }, [mapa, predios])

  useEffect(() => {
    if (!mapa) return
    mapa.setFilter('seleccion', ['==', ['get', 'uuid'], seleccionado ?? ''])
    const caja = predios?.features.find((f) => f.id === seleccionado)?.bbox
    if (caja) mapa.fitBounds(caja as LngLatBoundsLike, { padding: 120, maxZoom: 18 })
  }, [mapa, predios, seleccionado])

  return (
    <div className={cn('relative overflow-hidden rounded-md border border-border', className)}>
      <div ref={nodo} className="size-full" role="region" aria-label="Mapa de tus predios. La lista a un lado tiene la misma información." />
      <div className="absolute left-3 top-3 flex flex-col gap-2">
        <div role="group" aria-label="Fondo del mapa" className="flex overflow-hidden rounded-sm border border-border bg-background shadow-sm">
          {(['plano', 'satelite'] as const).map((b) => (
            <button
              key={b}
              type="button"
              aria-pressed={base === b}
              onClick={() => setBase(b)}
              className="px-3 py-1.5 text-sd font-semibold aria-pressed:bg-primary aria-pressed:text-primary-foreground"
            >
              {b === 'plano' ? 'Plano' : 'Satelital'}
            </button>
          ))}
        </div>
        <fieldset className="rounded-sm border border-border bg-background px-3 py-2 text-sd shadow-sm">
          <legend className="sr-only">Capas</legend>
          {(['manzanas', 'calles'] as const).map((c) => (
            <label key={c} className="flex items-center gap-2 py-0.5">
              <input type="checkbox" checked={capas[c]} onChange={(e) => setCapas((a) => ({ ...a, [c]: e.target.checked }))} className="accent-primary" />
              {c === 'manzanas' ? 'Manzanas' : 'Nombres de calles'}
            </label>
          ))}
        </fieldset>
      </div>
    </div>
  )
}
