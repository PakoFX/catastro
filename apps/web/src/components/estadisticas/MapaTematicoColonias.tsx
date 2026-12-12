import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl from 'maplibre-gl'
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { z } from 'zod'

import { plegarCreditos } from '@/components/mapa/creditos'
import { COLONIAS, ESTILO, LIMITES, verFondo } from '@/components/mapa/estilo'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

type ValorColonia = { intensidad: number; etiqueta: string }
const fuenteColonias = { source: 'colonias', sourceLayer: 'colonias' }
const coloniaTesela = z.object({
  id: z.union([z.number().int(), z.string().regex(/^\d+$/).transform(Number)]),
  properties: z.object({ nombre: z.string().catch('') }),
})

export function MapaTematicoColonias({ titulo, descripcion, valores, sinDatos, leyenda, children }: {
  titulo: string
  descripcion: string
  valores: ReadonlyMap<number, ValorColonia>
  sinDatos: string
  leyenda: ReactNode
  children?: ReactNode
}) {
  const encabezado = useId()
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [punta, setPunta] = useState<{ x: number; y: number; id: number; nombre: string }>()
  const oscuro = useTemaOscuro()

  useEffect(() => {
    const m = new maplibregl.Map({
      container: nodo.current!,
      style: {
        ...ESTILO,
        layers: [
          ...ESTILO.layers.filter((l) => l.id === 'fondo' || l.id.startsWith('plano')),
          {
            id: 'colonias-relleno',
            type: 'fill',
            source: 'colonias',
            'source-layer': 'colonias',
            paint: {
              'fill-opacity': ['case', ['==', ['feature-state', 'intensidad'], null], 0,
                ['interpolate', ['linear'], ['feature-state', 'intensidad'], 0, 0.08, 100, 0.75]],
            },
          },
          { id: 'colonias-borde', type: 'line', source: 'colonias', 'source-layer': 'colonias', paint: { 'line-width': 1 } },
        ],
      },
      // #866: abre con todas las colonias a la vista, para compararlas sin alejar el mapa.
      bounds: COLONIAS,
      fitBoundsOptions: { padding: 16 },
      ...LIMITES,
      attributionControl: { compact: true },
    })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    plegarCreditos(m)
    m.on('mousemove', 'colonias-relleno', (e) => {
      const colonia = coloniaTesela.safeParse(e.features?.[0])
      if (colonia.success) {
        setPunta({ x: e.point.x, y: e.point.y, id: colonia.data.id, nombre: colonia.data.properties.nombre })
      }
    })
    m.on('mouseleave', 'colonias-relleno', () => setPunta(undefined))
    m.on('load', () => setMapa(m))
    // #866: si el recuadro cambia de tamaño (pestaña que se muestra, primera carga), el lienzo lo sigue.
    const observador = new ResizeObserver(() => m.resize())
    observador.observe(nodo.current!)
    return () => (observador.disconnect(), m.remove())
  }, [])

  useEffect(() => {
    if (!mapa) return
    verFondo(mapa, 'plano')
    mapa.setPaintProperty('colonias-relleno', 'fill-color', colorDeToken('--primary'))
    mapa.setPaintProperty('colonias-borde', 'line-color', colorDeToken('--border'))
  }, [mapa, oscuro])

  useEffect(() => {
    if (!mapa) return
    mapa.removeFeatureState(fuenteColonias)
    for (const [id, { intensidad }] of valores) {
      mapa.setFeatureState({ ...fuenteColonias, id }, { intensidad })
    }
  }, [mapa, valores])

  return (
    <section className="flex flex-col gap-4 rounded-xl border bg-card p-6 shadow-sm" aria-labelledby={encabezado}>
      <div className="flex flex-wrap items-end justify-between gap-3">
        <h2 id={encabezado} className="text-sh1">{titulo}</h2>
        {children}
      </div>
      <div className="relative h-96 overflow-hidden rounded-md border border-border">
        <div ref={nodo} className="size-full" role="region" aria-label={descripcion} />
        {punta && (
          <div
            role="status"
            className="pointer-events-none absolute z-10 rounded-md border bg-popover px-3 py-2 text-sd text-popover-foreground shadow-md"
            style={{ left: punta.x + 12, top: punta.y + 12 }}
          >
            <p className="font-semibold">{punta.nombre}</p>
            <p className="tabular-nums">{valores.get(punta.id)?.etiqueta ?? sinDatos}</p>
          </div>
        )}
      </div>
      <div className="flex flex-wrap items-center gap-3 text-sd text-muted-foreground" aria-hidden>{leyenda}</div>
    </section>
  )
}
