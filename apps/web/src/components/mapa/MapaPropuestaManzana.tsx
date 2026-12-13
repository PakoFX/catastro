import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type LngLatBoundsLike, type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef } from 'react'

import { Simbologia } from '@/components/mapa/Simbologia'
import { plegarCreditos } from '@/components/mapa/creditos'
import { ESTILO, LIMITES, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

type Anillo = number[][]

const coleccion = (anillo?: Anillo | null): GeoJSON.FeatureCollection => ({
  type: 'FeatureCollection',
  features: anillo?.length ? [{ type: 'Feature', properties: {}, geometry: { type: 'Polygon', coordinates: [[...anillo, anillo[0]!]] } }] : [],
})

/** Caja [oeste, sur, este, norte] que envuelve todos los anillos. */
function caja(anillos: Anillo[]): LngLatBoundsLike | undefined {
  const puntos = anillos.flat()
  if (puntos.length === 0) return undefined
  const xs = puntos.map((p) => p[0]!)
  const ys = puntos.map((p) => p[1]!)
  return [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)]
}

/**
 * #490: lo que el Director ve antes de decidir una manzana propuesta: la manzana (relleno), el lote de la orden que la
 * originó (punteado), el contorno de la región donde quedaría y la cartografía vigente alrededor. Solo lectura.
 */
export function MapaPropuestaManzana({ poligono, lote, region }: { poligono: Anillo; lote?: Anillo | null; region?: number | null }) {
  const oscuro = useTemaOscuro()
  const nodo = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const estilo: StyleSpecification = {
      ...ESTILO,
      sources: {
        ...ESTILO.sources,
        propuesta: { type: 'geojson', data: coleccion(poligono) },
        lote: { type: 'geojson', data: coleccion(lote) },
      },
      layers: [
        ...ESTILO.layers.filter((l) => l.id !== 'satelite' && !l.id.startsWith('predios') && l.id !== 'seleccion'),
        {
          id: 'region-propuesta',
          type: 'line',
          source: 'regiones',
          'source-layer': 'regiones',
          filter: ['==', ['id'], region ?? -1],
          paint: { 'line-width': 3, 'line-dasharray': [3, 2] },
        },
        { id: 'propuesta-relleno', type: 'fill', source: 'propuesta', paint: { 'fill-opacity': 0.3 } },
        { id: 'propuesta-borde', type: 'line', source: 'propuesta', paint: { 'line-width': 3 } },
        { id: 'lote', type: 'line', source: 'lote', paint: { 'line-width': 2, 'line-dasharray': [2, 2] } },
      ],
    }
    const limites = caja([poligono, ...(lote ? [lote] : [])])
    const m = new maplibregl.Map({
      container: nodo.current!,
      style: estilo,
      ...LIMITES,
      ...(limites ? { bounds: limites, fitBoundsOptions: { padding: 48, maxZoom: 19 } } : {}),
      attributionControl: { compact: true },
    })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    plegarCreditos(m)
    m.on('load', () => {
      verFondo(m, 'plano')
      pintarCartografia(m, 'plano')
      m.setPaintProperty('region-propuesta', 'line-color', colorDeToken('--destructive'))
      m.setPaintProperty('propuesta-relleno', 'fill-color', colorDeToken('--primary'))
      m.setPaintProperty('propuesta-borde', 'line-color', colorDeToken('--primary'))
      m.setPaintProperty('lote', 'line-color', colorDeToken('--progress'))
    })
    return () => m.remove()
  }, [poligono, lote, region, oscuro])

  return (
    <div className="flex flex-col gap-2">
      <div className="relative h-80 overflow-hidden rounded-md border border-border sm:h-96">
        {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
        <div className="absolute inset-0">
          <div
            ref={nodo}
            className="size-full"
            role="img"
            aria-label="Mapa de la manzana propuesta, el lote que la originó y el límite de su región"
          />
        </div>
      </div>
      <Simbologia base="plano" vista="propuesta" />
      <ul className="flex flex-wrap gap-x-5 gap-y-1 text-sd text-muted-foreground">
        <li className="flex items-center gap-2">
          <span aria-hidden className="inline-block size-3 rounded-xs border-2 border-primary bg-primary/30" /> Manzana propuesta
        </li>
        {lote && (
          <li className="flex items-center gap-2">
            <span aria-hidden className="inline-block h-0 w-4 border-t-2 border-dashed border-progress" /> Lote de la orden
          </li>
        )}
        {region != null && (
          <li className="flex items-center gap-2">
            <span aria-hidden className="inline-block h-0 w-4 border-t-2 border-dashed border-destructive" /> Límite de la región
          </li>
        )}
      </ul>
    </div>
  )
}
