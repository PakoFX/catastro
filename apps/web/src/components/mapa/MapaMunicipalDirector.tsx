import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { Boton3D } from '@/components/mapa/Boton3D'
import { CENTRO, ESTILO, LIMITES, pintarCartografia, verFondo, ZOOM, type Base } from '@/components/mapa/estilo'
import { activarVolumen, capasVolumen, colorPorCategoria, pintarVolumen } from '@/components/mapa/vista3d'
import { entorno } from '@/lib/entorno'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'

const tiles = new URL(`${entorno.VITE_API_URL}/api/v1/tiles/predios/{z}/{x}/{y}.mvt`, location.origin).href.replace(/%7B/g, '{').replace(/%7D/g, '}')

const ESTILO_MUNICIPAL: StyleSpecification = {
  ...ESTILO,
  sources: {
    ...ESTILO.sources,
    mvtPredios: {
      type: 'vector',
      tiles: [tiles],
      minzoom: 15,
      maxzoom: 20,
    },
  },
  layers: [
    ...ESTILO.layers.filter((l) => !l.id.startsWith('predios') && l.id !== 'seleccion'),
    {
      id: 'lotes-relleno',
      type: 'fill',
      source: 'mvtPredios',
      'source-layer': 'predios',
      minzoom: ZOOM.lotesDesde,
      // Color por categoría (RF-MAP-07): lo pone `pintar` con los tokens de theme.css.
      paint: { 'fill-opacity': 0.45 },
    },
    {
      id: 'lotes-linea',
      type: 'line',
      source: 'mvtPredios',
      'source-layer': 'predios',
      minzoom: ZOOM.lotesDesde,
      paint: { 'line-width': 1.2 },
    },
    ...capasVolumen('lotes-3d', 'mvtPredios', 'predios', ZOOM.lotesDesde),
    {
      id: 'lote-seleccionado',
      type: 'line',
      source: 'mvtPredios',
      'source-layer': 'predios',
      minzoom: ZOOM.lotesDesde,
      filter: ['==', ['get', 'id'], ''],
      paint: { 'line-width': 3.5 },
    },
  ],
}

const CAPAS = {
  regiones: { texto: 'Regiones / Zonas', capas: ['regiones', 'regiones-nombre'] },
  colonias: { texto: 'Colonias', capas: ['colonias', 'colonias-nombre'] },
  manzanas: { texto: 'Manzanas', capas: ['manzanas', 'manzanas-numero'] },
  calles: { texto: 'Calles', capas: ['calles'] },
  lotes: { texto: 'Lotes / Casas (z≥16.5)', capas: ['lotes-relleno', 'lotes-linea'] },
} as const
type Capa = keyof typeof CAPAS

export function MapaMunicipalDirector({
  predioSeleccionado,
  onSeleccionarPredio,
  className,
}: {
  predioSeleccionado?: string
  onSeleccionarPredio: (uuid: string) => void
  className?: string
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [base, setBase] = useState<Base>('plano')
  const [capas, setCapas] = useState<Record<Capa, boolean>>({
    regiones: true,
    colonias: true,
    manzanas: true,
    calles: true,
    lotes: true,
  })
  const oscuro = useTemaOscuro()
  const alSeleccionar = useRef(onSeleccionarPredio)
  alSeleccionar.current = onSeleccionarPredio

  useEffect(() => {
    const m = new maplibregl.Map({
      container: nodo.current!,
      style: ESTILO_MUNICIPAL,
      center: CENTRO,
      zoom: 13,
      ...LIMITES,
      attributionControl: { compact: true },
    })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')

    m.on('click', 'lotes-relleno', (e) => {
      const id = e.features?.[0]?.properties?.id
      if (typeof id === 'string') {
        alSeleccionar.current(id)
      }
    })

    m.on('mouseenter', 'lotes-relleno', () => {
      m.getCanvas().style.cursor = 'pointer'
    })
    m.on('mouseleave', 'lotes-relleno', () => {
      m.getCanvas().style.cursor = ''
    })

    let soltar3d = () => {}
    m.on('load', () => {
      soltar3d = activarVolumen(m, 'lotes-3d')
      setMapa(m)
    })
    return () => {
      soltar3d()
      m.remove()
    }
  }, [])

  useEffect(() => {
    if (!mapa) return
    verFondo(mapa, base)
    for (const [c, { capas: ids }] of Object.entries(CAPAS)) {
      for (const id of ids) {
        if (mapa.getLayer(id)) {
          mapa.setLayoutProperty(id, 'visibility', capas[c as Capa] ? 'visible' : 'none')
        }
      }
    }
    pintarCartografia(mapa, base)
    mapa.setPaintProperty('lotes-relleno', 'fill-color', colorPorCategoria(colorDeToken('--mapa-baldio')))
    mapa.setPaintProperty('lotes-linea', 'line-color', colorDeToken(base === 'plano' ? '--primary' : '--background'))
    mapa.setPaintProperty('lote-seleccionado', 'line-color', colorDeToken('--progress'))
    pintarVolumen(mapa, 'lotes-3d', base)
  }, [mapa, base, capas, oscuro])

  useEffect(() => {
    if (!mapa || !mapa.getLayer('lote-seleccionado')) return
    mapa.setFilter('lote-seleccionado', ['==', ['get', 'id'], predioSeleccionado ?? ''])
  }, [mapa, predioSeleccionado])

  return (
    <div className={cn('relative overflow-hidden rounded-md border border-border bg-card', className)}>
      <div ref={nodo} className="size-full" role="region" aria-label="Mapa Catastral Municipal" />
      
      <div className="absolute left-3 top-3 flex flex-col gap-2 z-10 max-w-xs">
        <div className="flex gap-2">
          <Boton3D mapa={mapa} />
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
        </div>

        <fieldset className="rounded-sm border border-border bg-background/95 backdrop-blur-xs px-3 py-2 text-sd shadow-sm">
          <legend className="font-semibold text-xs text-muted-foreground uppercase tracking-wide mb-1">Capas visuales</legend>
          {(Object.keys(CAPAS) as Capa[]).map((c) => (
            <label key={c} className="flex items-center gap-2 py-0.5 text-xs font-medium cursor-pointer">
              <input
                type="checkbox"
                checked={capas[c]}
                onChange={(e) => setCapas((a) => ({ ...a, [c]: e.target.checked }))}
                className="accent-primary rounded-xs"
              />
              {CAPAS[c].texto}
            </label>
          ))}
        </fieldset>
      </div>

      <div className="absolute bottom-3 left-3 bg-background/90 backdrop-blur-xs border border-border rounded-sm px-3 py-1.5 text-xs text-muted-foreground shadow-sm pointer-events-none">
        💡 Acerca el mapa con la rueda del ratón (z≥16.5) para ver las casas/lotes y haz clic sobre cualquiera para ver su información y dueño.
      </div>
    </div>
  )
}
