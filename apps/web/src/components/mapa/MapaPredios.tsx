import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type GeoJSONSource, type GeoJSONSourceSpecification, type LngLatBoundsLike } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import type { ColeccionPrediosOutput } from '@/lib/api/modelos'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'

import { type Base, CENTRO, ESTILO, pintarCartografia, verFondo } from './estilo'

// Cada casilla prende o apaga sus capas; cuál se ve en cada zoom lo decide el estilo (ZOOM).
const CAPAS = {
  regiones: { texto: 'Regiones', capas: ['regiones', 'regiones-nombre'] },
  colonias: { texto: 'Colonias', capas: ['colonias', 'colonias-nombre'] },
  manzanas: { texto: 'Manzanas', capas: ['manzanas', 'manzanas-numero'] },
  calles: { texto: 'Nombres de calles', capas: ['calles'] },
} as const
type Capa = keyof typeof CAPAS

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
  const [capas, setCapas] = useState<Record<Capa, boolean>>({ regiones: true, colonias: true, manzanas: true, calles: false })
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
    verFondo(mapa, base, oscuro)
    for (const [c, { capas: ids }] of Object.entries(CAPAS)) {
      for (const id of ids) mapa.setLayoutProperty(id, 'visibility', capas[c as Capa] ? 'visible' : 'none')
    }
    pintarCartografia(mapa, base)
    const primario = colorDeToken('--primary')
    mapa.setPaintProperty('fondo', 'background-color', colorDeToken('--background'))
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
          {(Object.keys(CAPAS) as Capa[]).map((c) => (
            <label key={c} className="flex items-center gap-2 py-0.5">
              <input type="checkbox" checked={capas[c]} onChange={(e) => setCapas((a) => ({ ...a, [c]: e.target.checked }))} className="accent-primary" />
              {CAPAS[c].texto}
            </label>
          ))}
        </fieldset>
      </div>
    </div>
  )
}
