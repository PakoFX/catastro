import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type StyleSpecification, type VectorSourceSpecification } from 'maplibre-gl'
import { type ReactNode, useEffect, useRef } from 'react'

import { ESTILO, LIMITES, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'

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
  className,
  children,
}: {
  capa: CapaArea
  elegido?: number
  onElegir: (id: number) => void
  etiqueta: string
  className?: string
  /** Lo que va encima del mapa, arriba a la izquierda (como en el editor). */
  children?: ReactNode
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
    // Solo se ven los contornos y los nombres de lo que se elige, en todos los zooms: así las AGEB no se confunden con
    // las colonias. El nombre conserva su id para que `pintarCartografia` le dé color.
    const nombre = ESTILO.layers.find((l) => l.id === `${capa}-nombre`)
    const sinZoom = nombre && (({ minzoom: _min, maxzoom: _max, ...resto }) => resto as typeof nombre)(nombre)
    const estilo: StyleSpecification = {
      ...ESTILO,
      // Las regiones se piden desde el zoom 10 (en el visor, desde el 12): así todo el municipio se puede elegir.
      sources: { ...ESTILO.sources, regiones: { ...(ESTILO.sources.regiones as VectorSourceSpecification), minzoom: 10 } },
      layers: [
        ...ESTILO.layers.filter(
          (l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion' && !/^(regiones|colonias)(-nombre)?$/.test(l.id),
        ),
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
        ...(sinZoom ? [sinZoom] : []),
      ],
    }
    // Abre con todo el municipio a la vista: así todo se puede elegir desde el inicio. El límite del visor no deja ver el
    // municipio completo (la vista tiene que caber dentro), por eso aquí es un poco más amplio.
    const [[oeste, sur], [este, norte]] = LIMITES.maxBounds
    const m = new maplibregl.Map({
      container: nodo.current!,
      style: estilo,
      maxBounds: [[oeste - 0.15, sur - 0.15], [este + 0.15, norte + 0.15]],
      minZoom: 10,
      bounds: LIMITES.maxBounds,
      fitBoundsOptions: { padding: 16 },
      attributionControl: false,
    })
    mapa.current = m
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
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
        else {
          // Fuera de la vista sus teselas no están: se aleja a todo el municipio y lo busca otra vez.
          m.once('idle', () => {
            const otra = cajaDe(m, capa, elegido)
            if (otra) m.fitBounds(otra, { padding: 48, maxZoom: 16 })
          })
          m.fitBounds(LIMITES.maxBounds, { padding: 16, animate: false })
        }
      }
      delMapa.current = false
    }
    if (m.isStyleLoaded()) aplicar()
    else m.once('idle', aplicar)
  }, [elegido, capa])

  return (
    <section className={cn('flex h-[28rem] flex-col overflow-hidden rounded-md border border-border bg-card', className)}>
      <div className="relative min-h-0 flex-1">
        {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
        <div className="absolute inset-0">
          <div ref={nodo} className="size-full" role="img" aria-label={etiqueta} />
        </div>
        {children && <div className="pointer-events-none absolute top-3 left-3 z-10 max-w-[calc(100%-5rem)]">{children}</div>}
      </div>
      {/* Como en el editor: la simbología y la fuente en una barra, sin los créditos de MapLibre encima del mapa. */}
      <div className="flex flex-wrap items-center justify-center gap-x-4 border-t border-border bg-background">
        {/* En este mapa solo se ve lo que se elige, con su propio trazo: la simbología general no aplica. */}
        <ul aria-label="Simbología del mapa" className="flex flex-wrap items-center gap-x-3 px-2 py-1.5 text-xs [&>li]:flex [&>li]:items-center [&>li]:gap-1">
          <li>
            <span aria-hidden className="inline-block h-3 w-4 border border-primary bg-primary/10" /> {capa === 'colonias' ? 'Colonia' : 'Región'}
          </li>
          <li>
            <span aria-hidden className="inline-block h-3 w-4 border-2 border-primary bg-primary/40" /> Elegida
          </li>
        </ul>
        <p className="px-2 py-1 text-xs text-muted-foreground">Fuente: INEGI, Marco Geoestadístico 2025 · © OpenStreetMap · Colonias: INE e INEGI</p>
      </div>
    </section>
  )
}
