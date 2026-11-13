import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type LngLatBoundsLike, type StyleSpecification } from 'maplibre-gl'
import { MousePointer2, Pentagon } from 'lucide-react'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import { type GeoJSONStoreFeatures, TerraDraw, TerraDrawPolygonMode, TerraDrawSelectMode } from 'terra-draw'
import { TerraDrawMapLibreGLAdapter } from 'terra-draw-maplibre-gl-adapter'

import { CENTRO, ESTILO } from '@/components/mapa/MapaPredios'
import { Button } from '@/components/ui/button'
import { entorno } from '@/lib/entorno'
import type { Vertice } from '@/lib/ordenes'
import { colorDeToken, hexDeToken, useTemaOscuro } from '@/lib/tema'

// Predios existentes con RLS (MVT de la API, ERS §10.1), para ver traslapes mientras se traza.
const tiles = new URL(`${entorno.VITE_API_URL}/api/v1/tiles/predios/{z}/{x}/{y}.mvt`, location.origin).href.replace(/%7B/g, '{').replace(/%7D/g, '}')
const ESTILO_EDITOR: StyleSpecification = {
  ...ESTILO,
  sources: { ...ESTILO.sources, existentes: { type: 'vector', tiles: [tiles], minzoom: 15, maxzoom: 20 } },
  layers: [
    ...ESTILO.layers.filter((l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion'),
    { id: 'existentes', type: 'line', source: 'existentes', 'source-layer': 'predios', paint: { 'line-width': 1, 'line-opacity': 0.6 } },
  ],
}

type Modo = 'select' | 'polygon'
const redondear = (n: number) => Math.round(n * 1e7) / 1e7
const anilloDe = (f?: GeoJSONStoreFeatures): Vertice[] =>
  f?.geometry.type === 'Polygon' ? (f.geometry.coordinates[0] ?? []).slice(0, -1).map(([x = 0, y = 0]) => [redondear(x), redondear(y)]) : []

/**
 * Mapa del editor (RF-EDI-01/02): Terra Draw para trazar y mover vértices. Controlado:
 * `vertices` manda y cada trazo terminado avisa con `onCambiar`. `children` va encima del mapa.
 */
export function MapaEditor({
  vertices,
  onCambiar,
  editable,
  caja: cajaColonia,
  children,
}: {
  vertices: Vertice[]
  onCambiar: (v: Vertice[]) => void
  editable: boolean
  caja?: number[] | null
  children?: ReactNode
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [dibujo, setDibujo] = useState<TerraDraw>()
  const [modo, setModo] = useState<Modo>('select')
  const oscuro = useTemaOscuro()
  const avisar = useRef(onCambiar)
  avisar.current = onCambiar
  const caja = useRef(cajaColonia)
  const encuadrado = useRef(false)

  useEffect(() => {
    const m = new maplibregl.Map({ container: nodo.current!, style: ESTILO_EDITOR, center: CENTRO, zoom: 17, attributionControl: { compact: true } })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    let d: TerraDraw | undefined
    m.on('load', () => {
      const c = caja.current
      if (c?.length === 4) m.fitBounds(c as LngLatBoundsLike, { padding: 40, duration: 0 })
      const color = hexDeToken('--primary')
      d = new TerraDraw({
        adapter: new TerraDrawMapLibreGLAdapter({ map: m }),
        modes: [
          new TerraDrawPolygonMode({ styles: { fillColor: color, outlineColor: color, fillOpacity: 0.25, outlineWidth: 2 } }),
          new TerraDrawSelectMode({
            flags: { polygon: { feature: { draggable: true, coordinates: { draggable: true, midpoints: true, deletable: true } } } },
            styles: { selectedPolygonColor: color, selectedPolygonOutlineColor: color, selectedPolygonFillOpacity: 0.25 },
          }),
        ],
      })
      d.start()
      d.on('finish', (id) => {
        const todos = d!.getSnapshot()
        d!.removeFeatures(todos.filter((f) => f.id !== id && f.geometry.type === 'Polygon').map((f) => f.id!))
        const anillo = anilloDe(d!.getSnapshotFeature(id))
        if (anillo.length >= 3) avisar.current(anillo)
      })
      setDibujo(d)
      setMapa(m)
    })
    return () => {
      d?.stop()
      m.remove()
    }
  }, [])

  // Lo que diga `vertices` (tabla, descartar, servidor) se refleja en el dibujo.
  useEffect(() => {
    if (!dibujo) return
    const anillo = anilloDe(dibujo.getSnapshot().find((f) => f.geometry.type === 'Polygon'))
    if (JSON.stringify(anillo) === JSON.stringify(vertices)) return
    dibujo.clear()
    if (vertices.length < 3) return
    dibujo.addFeatures([{ type: 'Feature', geometry: { type: 'Polygon', coordinates: [[...vertices, vertices[0]!]] }, properties: { mode: 'polygon' } }])
    // El primer trazo que llega (borrador guardado) centra el mapa; después manda el editor.
    if (encuadrado.current || !mapa) return
    encuadrado.current = true
    const b = vertices.reduce((a, v) => a.extend(v), new maplibregl.LngLatBounds(vertices[0], vertices[0]))
    mapa.fitBounds(b, { padding: 120, maxZoom: 19, duration: 0 })
  }, [dibujo, mapa, vertices])

  useEffect(() => dibujo?.setMode(editable ? modo : 'static'), [dibujo, editable, modo])

  // Colores del tema (tokens de theme.css), como en MapaPredios.
  useEffect(() => {
    if (!mapa) return
    mapa.setPaintProperty('fondo', 'background-color', colorDeToken('--background'))
    mapa.setPaintProperty('manzanas-relleno', 'fill-color', colorDeToken('--muted'))
    mapa.setPaintProperty('manzanas', 'line-color', colorDeToken('--border'))
    mapa.setPaintProperty('calles', 'text-color', colorDeToken('--foreground'))
    mapa.setPaintProperty('calles', 'text-halo-color', colorDeToken('--background'))
    mapa.setPaintProperty('existentes', 'line-color', colorDeToken('--muted-foreground'))
  }, [mapa, oscuro])

  return (
    <section className="relative min-h-[420px] overflow-hidden rounded-md border border-border lg:h-full">
      {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
      <div className="absolute inset-0">
        <div
          ref={nodo}
          className="size-full"
          role="region"
          aria-label="Mapa del trazo. La tabla de vértices a un lado tiene la misma información y se puede editar."
        />
      </div>
      <div className="relative m-4 flex flex-wrap items-center gap-3">
        {editable && (
          <div role="group" aria-label="Herramientas de trazo" className="flex gap-1 rounded-lg border bg-card p-1 shadow-md">
            <Button variant={modo === 'select' ? 'default' : 'ghost'} size="icon" aria-label="Seleccionar" aria-pressed={modo === 'select'} onClick={() => setModo('select')} className="size-11">
              <MousePointer2 aria-hidden />
            </Button>
            <Button variant={modo === 'polygon' ? 'default' : 'ghost'} size="icon" aria-label="Trazar polígono" aria-pressed={modo === 'polygon'} onClick={() => setModo('polygon')} className="size-11">
              <Pentagon aria-hidden />
            </Button>
          </div>
        )}
        {children}
      </div>
    </section>
  )
}
