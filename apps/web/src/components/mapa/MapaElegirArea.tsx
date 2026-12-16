import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef } from 'react'

import { plegarCreditos } from '@/components/mapa/creditos'
import { ESTILO, LIMITES, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

export type CapaArea = 'colonias' | 'regiones'

/** Caja [oeste, sur, este, norte] de las geometrías que ya trajo el mapa para ese id. */
function cajaDe(m: maplibregl.Map, capa: CapaArea, id: number): [number, number, number, number] | undefined {
  const puntos = m
    .querySourceFeatures(capa, { sourceLayer: capa, filter: ['==', ['id'], id] })
    .flatMap((f) => {
      const g = f.geometry
      if (g.type === 'Polygon') return g.coordinates.flat()
      if (g.type === 'MultiPolygon') return g.coordinates.flat(2)
      return []
    })
  if (puntos.length === 0) return undefined
  const xs = puntos.map((p) => p[0]!)
  const ys = puntos.map((p) => p[1]!)
  return [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)]
}

/**
 * RF-VAL-01: el Gestor elige en el mapa la colonia (valor de suelo, servicio) o la región (zona) de su propuesta.
 * Un clic la elige y la resalta; si se elige desde la lista, el mapa se acerca a ella.
 */
export function MapaElegirArea({
  capa,
  elegido,
  onElegir,
  etiqueta,
}: {
  capa: CapaArea
  elegido?: number
  onElegir: (id: number) => void
  etiqueta: string
}) {
  const oscuro = useTemaOscuro()
  const nodo = useRef<HTMLDivElement>(null)
  const mapa = useRef<maplibregl.Map>(null)
  const elegir = useRef(onElegir)
  elegir.current = onElegir
  const actual = useRef(elegido)
  actual.current = elegido
  // El clic en el mapa ya deja la vista donde está: solo se acerca cuando el cambio viene de la lista.
  const delMapa = useRef(false)

  useEffect(() => {
    const estilo: StyleSpecification = {
      ...ESTILO,
      layers: [
        ...ESTILO.layers.filter((l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion'),
        { id: 'area-relleno', type: 'fill', source: capa, 'source-layer': capa, paint: { 'fill-opacity': 0.08 } },
        { id: 'area-borde', type: 'line', source: capa, 'source-layer': capa, paint: { 'line-width': 1.5 } },
        {
          id: 'area-elegida',
          type: 'fill',
          source: capa,
          'source-layer': capa,
          filter: ['==', ['id'], -1],
          paint: { 'fill-opacity': 0.35 },
        },
        {
          id: 'area-elegida-borde',
          type: 'line',
          source: capa,
          'source-layer': capa,
          filter: ['==', ['id'], -1],
          paint: { 'line-width': 3 },
        },
      ],
    }
    const m = new maplibregl.Map({ container: nodo.current!, style: estilo, ...LIMITES, bounds: LIMITES.maxBounds, attributionControl: { compact: true } })
    mapa.current = m
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    plegarCreditos(m)
    m.on('load', () => {
      verFondo(m, 'plano')
      pintarCartografia(m, 'plano')
      m.setPaintProperty('area-relleno', 'fill-color', colorDeToken('--primary'))
      m.setPaintProperty('area-borde', 'line-color', colorDeToken('--primary'))
      m.setPaintProperty('area-elegida', 'fill-color', colorDeToken('--primary'))
      m.setPaintProperty('area-elegida-borde', 'line-color', colorDeToken('--primary'))
      // Al cambiar de tema el mapa se vuelve a crear: conserva lo elegido.
      const filtro: maplibregl.FilterSpecification = ['==', ['id'], actual.current ?? -1]
      m.setFilter('area-elegida', filtro)
      m.setFilter('area-elegida-borde', filtro)
    })
    m.on('mouseenter', 'area-relleno', () => (m.getCanvas().style.cursor = 'pointer'))
    m.on('mouseleave', 'area-relleno', () => (m.getCanvas().style.cursor = ''))
    m.on('click', 'area-relleno', (e) => {
      const id = e.features?.[0]?.id
      if (typeof id !== 'number') return
      delMapa.current = true
      elegir.current(id)
    })
    return () => {
      mapa.current = null
      m.remove()
    }
  }, [capa, oscuro])

  useEffect(() => {
    const m = mapa.current
    if (!m) return
    const filtro: maplibregl.FilterSpecification = ['==', ['id'], elegido ?? -1]
    const aplicar = () => {
      m.setFilter('area-elegida', filtro)
      m.setFilter('area-elegida-borde', filtro)
      if (elegido != null && !delMapa.current) {
        const caja = cajaDe(m, capa, elegido)
        if (caja) m.fitBounds(caja, { padding: 48, maxZoom: 16 })
      }
      delMapa.current = false
    }
    if (m.isStyleLoaded()) aplicar()
    else m.once('idle', aplicar)
  }, [elegido, capa])

  return (
    <div className="relative h-[28rem] overflow-hidden rounded-md border border-border lg:h-[calc(100dvh-14rem)] lg:min-h-[32rem]">
      {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
      <div className="absolute inset-0">
        <div ref={nodo} className="size-full" role="img" aria-label={etiqueta} />
      </div>
    </div>
  )
}
