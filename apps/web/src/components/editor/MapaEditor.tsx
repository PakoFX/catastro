import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type GeoJSONSource, type LngLatBoundsLike, type StyleSpecification } from 'maplibre-gl'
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
  sources: {
    ...ESTILO.sources,
    existentes: { type: 'vector', tiles: [tiles], minzoom: 15, maxzoom: 20 },
    referencia: { type: 'geojson', data: { type: 'FeatureCollection', features: [] } },
  },
  layers: [
    ...ESTILO.layers.filter((l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion'),
    { id: 'existentes', type: 'line', source: 'existentes', 'source-layer': 'predios', paint: { 'line-width': 1, 'line-opacity': 0.6 } },
    // Predios de la propia orden (los que se fusionan, la madre): guía punteada.
    { id: 'referencia', type: 'line', source: 'referencia', paint: { 'line-width': 2, 'line-dasharray': [2, 2] } },
  ],
}

type Modo = 'select' | 'polygon'
const redondear = (n: number) => Math.round(n * 1e7) / 1e7
const anilloDe = (f?: GeoJSONStoreFeatures): Vertice[] =>
  f?.geometry.type === 'Polygon' ? (f.geometry.coordinates[0] ?? []).slice(0, -1).map(([x = 0, y = 0]) => [redondear(x), redondear(y)]) : []
const poligonosDe = (d: TerraDraw) => d.getSnapshot().filter((f) => f.geometry.type === 'Polygon')
const cerrado = (a: Vertice[]) => [[...a, a[0]!]]

/**
 * Mapa del editor (RF-EDI-01/02): Terra Draw para trazar y mover vértices. Controlado:
 * `lotes` manda y cada trazo terminado avisa con `onCambiar`. Con `maximo = 1` un trazo nuevo
 * reemplaza al anterior (alta, fusión); en una subdivisión cada trazo es un lote más.
 * `referencia`: contornos de los predios de la orden. `children` va encima del mapa.
 */
export function MapaEditor({
  lotes,
  onCambiar,
  maximo,
  referencia,
  editable,
  caja: cajaColonia,
  children,
}: {
  lotes: Vertice[][]
  onCambiar: (l: Vertice[][]) => void
  maximo: number
  referencia: Vertice[][]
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
  const tope = useRef(maximo)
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
        // Un solo polígono: el trazo nuevo reemplaza al anterior.
        if (tope.current === 1) d!.removeFeatures(poligonosDe(d!).filter((f) => f.id !== id).map((f) => f.id!))
        avisar.current(poligonosDe(d!).map(anilloDe).filter((a) => a.length >= 3))
      })
      setDibujo(d)
      setMapa(m)
    })
    return () => {
      d?.stop()
      m.remove()
    }
  }, [])

  // Lo que digan `lotes` (tabla, descartar, servidor) se refleja en el dibujo.
  useEffect(() => {
    if (!dibujo) return
    if (JSON.stringify(poligonosDe(dibujo).map(anilloDe)) === JSON.stringify(lotes)) return
    dibujo.clear()
    const completos = lotes.filter((l) => l.length >= 3)
    if (completos.length)
      dibujo.addFeatures(completos.map((l) => ({ type: 'Feature', geometry: { type: 'Polygon', coordinates: cerrado(l) }, properties: { mode: 'polygon' } })))
  }, [dibujo, lotes])

  // La referencia se pinta siempre; el primer trazo o referencia que llega centra el mapa.
  useEffect(() => {
    if (!mapa) return
    const features = referencia.filter((a) => a.length >= 3).map((a) => ({ type: 'Feature' as const, properties: {}, geometry: { type: 'Polygon' as const, coordinates: cerrado(a) } }))
    ;(mapa.getSource('referencia') as GeoJSONSource).setData({ type: 'FeatureCollection', features })
    const puntos = [...lotes, ...referencia].flat()
    if (encuadrado.current || !puntos.length) return
    encuadrado.current = true
    const b = puntos.reduce((a, v) => a.extend(v), new maplibregl.LngLatBounds(puntos[0], puntos[0]))
    mapa.fitBounds(b, { padding: 120, maxZoom: 19, duration: 0 })
  }, [mapa, lotes, referencia])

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
    mapa.setPaintProperty('referencia', 'line-color', colorDeToken('--progress'))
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
