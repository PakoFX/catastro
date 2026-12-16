import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type StyleSpecification } from 'maplibre-gl'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import { z } from 'zod'

import { ESTILO, LIMITES, martin, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'

export const ZOOM_CALLES = 14

const enteroPositivo = z.union([
  z.number().int().positive(),
  z.string().regex(/^\d+$/).transform(Number).refine((n) => Number.isSafeInteger(n) && n > 0),
])

const propiedadesTramo = z.object({
  nombre: z.string().trim().min(1).catch('Calle sin nombre'),
  colonia: z.string().trim().min(1).nullish().transform((v) => v ?? null).catch(null),
  valor_m2: z.number().nullish().transform((v) => v ?? null).catch(null),
  calle_id: enteroPositivo,
  colonia_id: enteroPositivo.nullish().transform((v) => v ?? null).catch(null),
})

export const CalleElegidaEsquema = z.object({
  tramoId: z.number().int().positive(),
  calleId: z.number().int().positive(),
  coloniaId: z.number().int().positive().nullable(),
  nombre: z.string().min(1),
  colonia: z.string().min(1).nullable(),
  valorMin: z.number().nullable(),
  valorMax: z.number().nullable(),
  tramos: z.number().int().positive(),
})
export type CalleElegida = z.infer<typeof CalleElegidaEsquema>

function filtroDe(elegida?: CalleElegida): maplibregl.FilterSpecification {
  if (!elegida) return ['==', ['id'], -1]
  if (elegida.coloniaId != null) {
    return ['all', ['==', ['get', 'calle_id'], elegida.calleId], ['==', ['get', 'colonia_id'], elegida.coloniaId]]
  }
  return ['==', ['id'], elegida.tramoId]
}

function resumirCalle(m: maplibregl.Map, tramoId: number, props: z.infer<typeof propiedadesTramo>): CalleElegida {
  const filtro: maplibregl.FilterSpecification =
    props.colonia_id != null
      ? ['all', ['==', ['get', 'calle_id'], props.calle_id], ['==', ['get', 'colonia_id'], props.colonia_id]]
      : ['==', ['id'], tramoId]
  const vistos = new Set<number>([tramoId])
  const valores: number[] = []
  if (props.valor_m2 != null) valores.push(props.valor_m2)
  for (const f of m.querySourceFeatures('valores_calle', { sourceLayer: 'valores_calle', filter: filtro })) {
    const id = enteroPositivo.safeParse(f.id)
    if (!id.success || vistos.has(id.data)) continue
    vistos.add(id.data)
    const v = z.number().safeParse(f.properties?.valor_m2)
    if (v.success) valores.push(v.data)
  }
  return {
    tramoId,
    calleId: props.calle_id,
    coloniaId: props.colonia_id,
    nombre: props.nombre,
    colonia: props.colonia,
    valorMin: valores.length > 0 ? Math.min(...valores) : null,
    valorMax: valores.length > 0 ? Math.max(...valores) : null,
    tramos: vistos.size,
  }
}

/**
 * RF-VAL-01: el Gestor elige en el mapa una calle dentro de su colonia para proponer valor de suelo.
 * Un clic en un tramo resalta todos los tramos de esa misma calle en esa colonia.
 */
export function MapaElegirCalle({
  elegida,
  caja,
  onElegir,
  etiqueta,
  className,
  children,
}: {
  elegida?: CalleElegida
  /** [oeste, sur, este, norte]: al elegir la calle en la lista, el mapa se acerca a ella. */
  caja?: readonly number[]
  onElegir: (calle: CalleElegida) => void
  etiqueta: string
  className?: string
  /** Lo que va encima del mapa, arriba a la izquierda (como en MapaElegirArea). */
  children?: ReactNode
}) {
  const oscuro = useTemaOscuro()
  const nodo = useRef<HTMLDivElement>(null)
  const mapa = useRef<maplibregl.Map>(null)
  const elegir = useRef(onElegir)
  elegir.current = onElegir
  const actual = useRef(elegida)
  actual.current = elegida
  const [zoomBajo, setZoomBajo] = useState(true)

  useEffect(() => {
    const base = ESTILO.layers.filter(
      (l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion' && !/^regiones(-nombre)?$/.test(l.id),
    )
    const trazos = base.filter((l) => l.type !== 'symbol')
    const rotulos = base.filter((l) => l.type === 'symbol')
    const estilo: StyleSpecification = {
      ...ESTILO,
      sources: {
        ...ESTILO.sources,
        valores_calle: { type: 'vector', tiles: [martin('valores_calle')], minzoom: ZOOM_CALLES, maxzoom: 20 },
      },
      layers: [
        ...trazos,
        {
          id: 'calle-linea',
          type: 'line',
          source: 'valores_calle',
          'source-layer': 'valores_calle',
          minzoom: ZOOM_CALLES,
          layout: { 'line-cap': 'round', 'line-join': 'round' },
          paint: { 'line-width': ['interpolate', ['linear'], ['zoom'], 14, 3, 18, 7], 'line-opacity': 0.35 },
        },
        {
          id: 'calle-elegida-borde',
          type: 'line',
          source: 'valores_calle',
          'source-layer': 'valores_calle',
          minzoom: ZOOM_CALLES,
          filter: ['==', ['id'], -1],
          layout: { 'line-cap': 'round', 'line-join': 'round' },
          paint: { 'line-width': ['interpolate', ['linear'], ['zoom'], 14, 7, 18, 13] },
        },
        {
          id: 'calle-elegida',
          type: 'line',
          source: 'valores_calle',
          'source-layer': 'valores_calle',
          minzoom: ZOOM_CALLES,
          filter: ['==', ['id'], -1],
          layout: { 'line-cap': 'round', 'line-join': 'round' },
          paint: { 'line-width': ['interpolate', ['linear'], ['zoom'], 14, 5, 18, 10] },
        },
        ...rotulos,
      ],
    }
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
    const actualizarZoom = () => setZoomBajo(m.getZoom() < ZOOM_CALLES)
    m.on('load', () => {
      verFondo(m, 'plano')
      pintarCartografia(m, 'plano')
      if (m.getLayer('calles')) m.moveLayer('calles')
      m.setPaintProperty('calle-linea', 'line-color', colorDeToken('--primary'))
      m.setPaintProperty('calle-elegida-borde', 'line-color', colorDeToken('--background'))
      m.setPaintProperty('calle-elegida', 'line-color', colorDeToken('--primary'))
      const filtro = filtroDe(actual.current)
      m.setFilter('calle-elegida-borde', filtro)
      m.setFilter('calle-elegida', filtro)
      actualizarZoom()
    })
    m.on('zoom', actualizarZoom)
    m.on('mousemove', (e) => {
      if (!m.isStyleLoaded()) return
      if (m.getZoom() < ZOOM_CALLES) {
        m.getCanvas().style.cursor = 'zoom-in'
        return
      }
      const caja: [maplibregl.PointLike, maplibregl.PointLike] = [
        [e.point.x - 6, e.point.y - 6],
        [e.point.x + 6, e.point.y + 6],
      ]
      m.getCanvas().style.cursor = m.queryRenderedFeatures(caja, { layers: ['calle-linea'] }).length > 0 ? 'pointer' : ''
    })
    m.on('click', (e) => {
      if (!m.isStyleLoaded()) return
      if (m.getZoom() < ZOOM_CALLES) {
        const reducido = window.matchMedia('(prefers-reduced-motion: reduce)').matches
        m.easeTo({ center: e.lngLat, zoom: ZOOM_CALLES + 1, duration: reducido ? 0 : 400 })
        return
      }
      const caja: [maplibregl.PointLike, maplibregl.PointLike] = [
        [e.point.x - 6, e.point.y - 6],
        [e.point.x + 6, e.point.y + 6],
      ]
      const tocado = m.queryRenderedFeatures(caja, { layers: ['calle-linea'] })[0]
      if (!tocado) return
      const tramo = enteroPositivo.safeParse(tocado.id)
      const props = propiedadesTramo.safeParse(tocado.properties)
      if (!tramo.success || !props.success) return
      elegir.current(resumirCalle(m, tramo.data, props.data))
    })
    return () => {
      mapa.current = null
      m.remove()
    }
  }, [oscuro])

  useEffect(() => {
    const m = mapa.current
    if (!m) return
    const filtro = filtroDe(elegida)
    const aplicar = () => {
      m.setFilter('calle-elegida-borde', filtro)
      m.setFilter('calle-elegida', filtro)
    }
    if (m.isStyleLoaded()) aplicar()
    else m.once('idle', aplicar)
  }, [elegida])

  useEffect(() => {
    const m = mapa.current
    if (!m || caja?.length !== 4) return
    const [oeste, sur, este, norte] = caja as [number, number, number, number]
    m.fitBounds([[oeste, sur], [este, norte]], { padding: 60, maxZoom: 17.5 })
  }, [caja])

  return (
    <section className={cn('flex h-[28rem] flex-col overflow-hidden rounded-md border border-border bg-card', className)}>
      <div className="relative min-h-0 flex-1">
        {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
        <div className="absolute inset-0">
          <div ref={nodo} className="size-full" role="img" aria-label={etiqueta} />
        </div>
        <div className="pointer-events-none absolute top-3 left-3 z-10 flex max-w-[calc(100%-5rem)] flex-col gap-2">
          {children}
          {zoomBajo && (
            <p role="status" className="w-fit rounded-lg border bg-card/95 px-4 py-2 text-sd text-muted-foreground shadow-md">
              Acércate para ver las calles
            </p>
          )}
        </div>
      </div>
      {/* Como en MapaElegirArea: la simbología del modo y la fuente en la barra inferior. */}
      <div className="flex flex-wrap items-center justify-center gap-x-4 border-t border-border bg-background">
        <ul aria-label="Simbología del mapa" className="flex flex-wrap items-center gap-x-3 px-2 py-1.5 text-xs [&>li]:flex [&>li]:items-center [&>li]:gap-1">
          <li>
            <span aria-hidden className="inline-block h-1 w-5 rounded-full bg-primary/40" /> Calle
          </li>
          <li>
            <span aria-hidden className="inline-block h-1.5 w-5 rounded-full bg-primary" /> Elegida
          </li>
        </ul>
        <p className="px-2 py-1 text-xs text-muted-foreground">Fuente: INEGI, Marco Geoestadístico 2025 · © OpenStreetMap · Colonias: INE e INEGI</p>
      </div>
    </section>
  )
}
