import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type GeoJSONSource, type GeoJSONSourceSpecification, type LngLatBoundsLike, type PaddingOptions } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { ControlesAsistencia } from '@/components/marco/ControlesAsistencia'
import type { ColeccionPrediosOutput } from '@/lib/api/modelos'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

import { Boton3D } from './Boton3D'
import { plegarCreditos } from './creditos'
import { type Base, CENTRO, ESTILO, fuentePredios, FUENTE_PREDIOS, LIMITES, limitarAlejamiento, pintarCartografia, verFondo } from './estilo'
import { Simbologia } from '@/components/mapa/Simbologia'
import { activarVolumen, capasVolumen, colorPorCategoria, pintarVolumen, predioEnPunto } from './vista3d'

// Cada casilla prende o apaga sus capas; cuál se ve en cada zoom lo decide el estilo (ZOOM).
const CAPAS = {
  regiones: { texto: 'Regiones', capas: ['regiones', 'regiones-nombre'] },
  colonias: { texto: 'Colonias', capas: ['colonias', 'colonias-nombre'] },
  manzanas: { texto: 'Manzanas', capas: ['manzanas', 'manzanas-numero'] },
  calles: { texto: 'Nombres de calles', capas: ['calles'] },
} as const
type Capa = keyof typeof CAPAS

/** Zoom al elegir un predio: cerca, para ver el lote y su cuadra y no media ciudad. */
const ZOOM_PREDIO = 19
const SIN_MARGEN: PaddingOptions = { top: 0, right: 0, bottom: 0, left: 0 }

/**
 * Mapa de predios propios (GeoJSON chico). Clic en un predio = `onSeleccionar(uuid)`.
 * `margen`: píxeles que tapan los paneles flotantes; el mapa centra y encuadra los predios en lo que queda libre.
 */
export function MapaPredios({
  predios,
  seleccionado,
  onSeleccionar,
  margen = SIN_MARGEN,
}: {
  predios?: ColeccionPrediosOutput
  seleccionado?: string
  onSeleccionar: (uuid: string) => void
  margen?: PaddingOptions
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [base, setBase] = useState<Base>('plano')
  const [capas, setCapas] = useState<Record<Capa, boolean>>({ regiones: true, colonias: true, manzanas: true, calles: false })
  const oscuro = useTemaOscuro()
  const alSeleccionar = useRef(onSeleccionar)
  alSeleccionar.current = onSeleccionar

  useEffect(() => {
    const m = new maplibregl.Map({ container: nodo.current!, style: ESTILO, center: CENTRO, zoom: 14, ...LIMITES, attributionControl: { compact: true } })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    plegarCreditos(m)
    limitarAlejamiento(m)
    // El edificio en 3D gana al lote plano que queda detrás de él (predioEnPunto).
    m.on('click', (e) => {
      const uuid = predioEnPunto(m, e.point, 'predios', 'uuid')
      if (uuid) alSeleccionar.current(uuid)
    })
    m.on('mousemove', (e) => {
      m.getCanvas().style.cursor = predioEnPunto(m, e.point, 'predios', 'uuid') ? 'pointer' : ''
    })
    m.on('style.load', () => {
      // Los lotes GeoJSON siguen dando la selección. El modelo viene de la tesela con RLS.
      m.addSource(FUENTE_PREDIOS, fuentePredios)
      for (const capa of capasVolumen) m.addLayer(capa, 'predios-lote')
      setMapa(m)
    })
    return () => {
      m.remove()
    }
  }, [])

  useEffect(() => {
    mapa?.setPadding(margen)
  }, [mapa, margen])

  // Fondo y colores siguen al tema (los tokens de theme.css, no hex sueltos).
  useEffect(() => {
    if (!mapa) return
    verFondo(mapa, base)
    for (const [c, { capas: ids }] of Object.entries(CAPAS)) {
      for (const id of ids) mapa.setLayoutProperty(id, 'visibility', capas[c as Capa] ? 'visible' : 'none')
    }
    pintarCartografia(mapa, base)
    mapa.setPaintProperty('predios', 'fill-color', colorPorCategoria(colorDeToken('--mapa-baldio')))
    mapa.setPaintProperty('predios-borde', 'line-color', colorDeToken(base === 'plano' ? '--primary' : '--snd-neutro-100'))
    mapa.setPaintProperty('seleccion', 'line-color', colorDeToken('--progress'))
    pintarVolumen(mapa)
  }, [mapa, base, capas, oscuro])

  useEffect(() => {
    if (mapa) return activarVolumen(mapa, base)
  }, [mapa, base])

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
    if (caja) mapa.fitBounds(caja as LngLatBoundsLike, { padding: 80, maxZoom: ZOOM_PREDIO })
  }, [mapa, predios, seleccionado])

  return (
    <>
      <div className="relative min-h-0 overflow-hidden">
        <div ref={nodo} className="size-full" role="region" aria-label="Mapa de tus predios. La lista a un lado tiene la misma información." />
        {/* Junto a los botones de acercar (arriba a la derecha): a la izquierda flotan los paneles de la pantalla. */}
        <div className="absolute right-12 top-2.5 flex flex-col items-end gap-2">
          <div className="flex gap-2">
            <Boton3D mapa={mapa} />
            <div role="group" aria-label="Fondo del mapa" className="flex overflow-hidden rounded-sm border border-border bg-background shadow-sm">
            {(['plano', 'satelite'] as const).map((b) => (
              <button
                key={b}
                type="button"
                aria-pressed={base === b}
                onClick={() => setBase(b)}
                className="px-3 py-1.5 text-sd font-semibold text-muted-foreground hover:bg-accent hover:text-accent-foreground aria-pressed:bg-primary aria-pressed:text-primary-foreground"
              >
                {b === 'plano' ? 'Plano' : 'Satelital'}
              </button>
            ))}
            </div>
          </div>
          <details className="rounded-sm border border-border bg-background text-sd shadow-sm">
            <summary className="cursor-pointer px-3 py-1.5 font-semibold">Capas</summary>
            <fieldset className="px-3 pb-2">
              <legend className="sr-only">Capas</legend>
              {(Object.keys(CAPAS) as Capa[]).map((c) => (
                <label key={c} className="flex items-center gap-2 py-0.5">
                  <input type="checkbox" checked={capas[c]} onChange={(e) => setCapas((a) => ({ ...a, [c]: e.target.checked }))} className="accent-primary" />
                  {CAPAS[c].texto}
                </label>
              ))}
            </fieldset>
          </details>
          <ControlesAsistencia className="static" />
        </div>
      </div>
      <Simbologia base={base} vista="propios" />
    </>
  )
}
