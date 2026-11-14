import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { CENTRO, ESTILO, martin, verFondo } from '@/components/mapa/MapaPredios'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

type Colonia = { colonia_id?: number | null; colonia: string; porcentajes: number[] }

/**
 * RF-EST-02: mapa temático. Cada colonia (capa pública de Martin) se pinta con el porcentaje de
 * sus predios que tiene el servicio elegido: un solo tono, más intenso = más cobertura.
 * La tabla de cobertura de la misma página tiene los mismos datos.
 */
export function MapaCobertura({ servicios, colonias }: { servicios: string[]; colonias?: Colonia[] }) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [servicio, setServicio] = useState(0)
  const [punta, setPunta] = useState<{ x: number; y: number; nombre: string; pct?: number }>()
  const oscuro = useTemaOscuro()
  const porId = useRef(new Map<number, number>())

  useEffect(() => {
    const m = new maplibregl.Map({
      container: nodo.current!,
      style: {
        ...ESTILO,
        sources: { ...ESTILO.sources, colonias: { type: 'vector', tiles: [martin('colonias')], minzoom: 10, maxzoom: 20 } },
        layers: [
          ...ESTILO.layers.filter((l) => l.id === 'fondo' || l.id.startsWith('plano')),
          {
            id: 'colonias-relleno',
            type: 'fill',
            source: 'colonias',
            'source-layer': 'colonias',
            paint: {
              'fill-opacity': ['case', ['==', ['feature-state', 'pct'], null], 0, ['interpolate', ['linear'], ['feature-state', 'pct'], 0, 0.08, 100, 0.75]],
            },
          },
          { id: 'colonias-borde', type: 'line', source: 'colonias', 'source-layer': 'colonias', paint: { 'line-width': 1 } },
        ],
      },
      center: CENTRO,
      zoom: 14.5,
      attributionControl: { compact: true },
    })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    m.on('mousemove', 'colonias-relleno', (e) => {
      const f = e.features?.[0]
      if (!f) return
      setPunta({ x: e.point.x, y: e.point.y, nombre: String(f.properties.nombre ?? ''), pct: porId.current.get(Number(f.id)) })
    })
    m.on('mouseleave', 'colonias-relleno', () => setPunta(undefined))
    m.on('load', () => setMapa(m))
    return () => m.remove()
  }, [])

  useEffect(() => {
    if (!mapa) return
    const primario = colorDeToken('--primary')
    mapa.setPaintProperty('fondo', 'background-color', colorDeToken('--background'))
    verFondo(mapa, 'plano', oscuro)
    mapa.setPaintProperty('colonias-relleno', 'fill-color', primario)
    mapa.setPaintProperty('colonias-borde', 'line-color', colorDeToken('--border'))
  }, [mapa, oscuro])

  // El color sigue a la colonia por su id; cambiar de servicio o de filtro solo cambia el estado.
  useEffect(() => {
    if (!mapa) return
    mapa.removeFeatureState({ source: 'colonias', sourceLayer: 'colonias' })
    porId.current.clear()
    for (const c of colonias ?? []) {
      if (c.colonia_id == null) continue
      const pct = c.porcentajes[servicio] ?? 0
      porId.current.set(c.colonia_id, pct)
      mapa.setFeatureState({ source: 'colonias', sourceLayer: 'colonias', id: c.colonia_id }, { pct })
    }
  }, [mapa, colonias, servicio])

  return (
    <section className="flex flex-col gap-4 rounded-xl border bg-card p-6 shadow-sm" aria-labelledby="mapa-cobertura">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <h2 id="mapa-cobertura" className="text-sh1">
          Mapa de cobertura por colonia
        </h2>
        <div className="flex w-full flex-col gap-2 sm:w-64">
          <Label htmlFor="servicio-mapa">Servicio</Label>
          <Select value={String(servicio)} onValueChange={(v) => setServicio(Number(v))}>
            <SelectTrigger id="servicio-mapa" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {servicios.map((s, i) => (
                <SelectItem key={s} value={String(i)}>
                  {s}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>
      <div className="relative h-96 overflow-hidden rounded-md border border-border">
        <div
          ref={nodo}
          className="size-full"
          role="region"
          aria-label={`Mapa de colonias según cobertura de ${servicios[servicio]?.toLowerCase() ?? 'servicios'}. La tabla de cobertura tiene los mismos datos.`}
        />
        {punta && (
          <div
            role="status"
            className="pointer-events-none absolute z-10 rounded-md border bg-popover px-3 py-2 text-sd text-popover-foreground shadow-md"
            style={{ left: punta.x + 12, top: punta.y + 12 }}
          >
            <p className="font-semibold">{punta.nombre}</p>
            <p className="tabular-nums">{punta.pct == null ? 'Sin predios con este filtro' : `${Math.round(punta.pct)} % con ${servicios[servicio]?.toLowerCase()}`}</p>
          </div>
        )}
      </div>
      <div className="flex items-center gap-3 text-sd text-muted-foreground" aria-hidden>
        <span>0 %</span>
        <span className="h-3 w-48 rounded-sm bg-linear-to-r from-primary/10 to-primary/75" />
        <span>100 %</span>
        <span className="ml-2 inline-block size-3 rounded-sm border border-border" />
        <span>sin predios</span>
      </div>
    </section>
  )
}
