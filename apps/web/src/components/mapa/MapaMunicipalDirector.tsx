import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type LngLatBoundsLike, type PaddingOptions, type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { Boton3D } from '@/components/mapa/Boton3D'
import { plegarCreditos } from '@/components/mapa/creditos'
import { CENTRO, ESTILO, fuente, fuentePredios, FUENTE_PREDIOS, LIMITES, pintarCartografia, verFondo, ZOOM, type Base } from '@/components/mapa/estilo'
import { activarVolumen, capasVolumen, colorPorCategoria, pintarVolumen, predioEnPunto } from '@/components/mapa/vista3d'
import { useGeometria } from '@/lib/api/endpoints/mapa/mapa'
import { useConsultaMedios } from '@/lib/pantalla'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'


const ESTILO_MUNICIPAL: StyleSpecification = {
  ...ESTILO,
  sources: {
    ...ESTILO.sources,
    [FUENTE_PREDIOS]: fuentePredios,
  },
  layers: [
    ...ESTILO.layers.filter((l) => !l.id.startsWith('predios') && l.id !== 'seleccion'),
    {
      id: 'lotes-relleno',
      type: 'fill',
      source: FUENTE_PREDIOS,
      'source-layer': 'predios',
      minzoom: ZOOM.lotesDesde,
      // Color por categoría (RF-MAP-07): lo pone `pintar` con los tokens de theme.css.
      paint: { 'fill-opacity': 0.45 },
    },
    {
      id: 'lotes-linea',
      type: 'line',
      source: FUENTE_PREDIOS,
      'source-layer': 'predios',
      minzoom: ZOOM.lotesDesde,
      paint: { 'line-width': 1.2 },
    },
    {
      // RF-MAP-02: número de lote (caracteres 15-17 de la clave de 22) desde z18.
      id: 'lotes-numero',
      type: 'symbol',
      source: FUENTE_PREDIOS,
      'source-layer': 'predios',
      minzoom: ZOOM.numeroLote,
      layout: { 'text-field': ['slice', ['coalesce', ['get', 'clave_catastral'], ''], 14, 17], 'text-font': fuente, 'text-size': 11 },
      paint: { 'text-halo-width': 1.5 },
    },
    ...capasVolumen,
    {
      id: 'lote-seleccionado',
      type: 'line',
      source: FUENTE_PREDIOS,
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
  lotes: { texto: 'Lotes / Casas', capas: ['lotes-relleno', 'lotes-linea'] },
} as const
type Capa = keyof typeof CAPAS

const SIN_MARGEN: PaddingOptions = { top: 0, right: 0, bottom: 0, left: 0 }

/**
 * `margen`: píxeles que tapa el panel flotante del visor (#716). El mapa centra el predio elegido en lo que queda libre
 * y solo da por «ya se ve» un lote que cabe ahí.
 * `onAcercar`: un clic antes de que se dibujen los lotes acerca el mapa a ese punto y lo avisa.
 */
export function MapaMunicipalDirector({
  predioSeleccionado,
  onSeleccionarPredio,
  onAcercar,
  margen = SIN_MARGEN,
  className,
}: {
  predioSeleccionado?: string
  onSeleccionarPredio: (uuid: string) => void
  onAcercar?: () => void
  margen?: PaddingOptions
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
  const alAcercar = useRef(onAcercar)
  alAcercar.current = onAcercar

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
    plegarCreditos(m)

    // El edificio en 3D gana al lote plano que queda detrás de él (predioEnPunto).
    m.on('click', (e) => {
      // #716: antes de z16.5 no hay lotes que elegir; el clic acerca a ese punto en vez de no hacer nada.
      if (m.getZoom() < ZOOM.lotesDesde) {
        m.easeTo({ center: e.lngLat, zoom: ZOOM.lotesDesde + 0.5 })
        alAcercar.current?.()
        return
      }
      const id = predioEnPunto(m, e.point, 'lotes-relleno', 'id')
      if (id) alSeleccionar.current(id)
    })
    m.on('mousemove', (e) => {
      m.getCanvas().style.cursor = predioEnPunto(m, e.point, 'lotes-relleno', 'id') ? 'pointer' : ''
    })

    m.on('style.load', () => {
      setMapa(m)
    })
    return () => {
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
    pintarVolumen(mapa)
  }, [mapa, base, capas, oscuro])

  useEffect(() => {
    if (mapa) return activarVolumen(mapa, base, capas.lotes)
  }, [mapa, base, capas.lotes])

  useEffect(() => {
    mapa?.setPadding(margen)
  }, [mapa, margen])

  useEffect(() => {
    if (!mapa || !mapa.getLayer('lote-seleccionado')) return
    mapa.setFilter('lote-seleccionado', ['==', ['get', 'id'], predioSeleccionado ?? ''])
  }, [mapa, predioSeleccionado])

  // Al elegir un predio desde la búsqueda o con ?predio= en la URL, el mapa va hasta él. Si ya se ve entero a
  // nivel de lotes (se eligió con un clic en el mapa), no se mueve.
  const geometria = useGeometria(predioSeleccionado ?? '', { query: { enabled: !!predioSeleccionado } })
  const caja = geometria.data?.status === 200 ? geometria.data.data.bbox : undefined
  useEffect(() => {
    if (!mapa || !caja || caja.length !== 4) return
    const [oeste, sur, este, norte] = caja as [number, number, number, number]
    // Con el mapa inclinado, getBounds() abarca más de lo que se ve: se proyectan las cuatro esquinas a la pantalla.
    const { width, height } = mapa.getCanvas().getBoundingClientRect()
    const esquinas: [number, number][] = [[oeste, sur], [oeste, norte], [este, sur], [este, norte]]
    // Solo cuenta lo que no tapa el panel (#716).
    const { top = 0, right = 0, bottom = 0, left = 0 } = mapa.getPadding()
    const enPantalla = esquinas.every((e) => {
      const { x, y } = mapa.project(e)
      return x >= left && y >= top && x <= width - right && y <= height - bottom
    })
    if (mapa.getZoom() >= ZOOM.lotesDesde && enPantalla) return
    mapa.fitBounds(caja as LngLatBoundsLike, { padding: 40, maxZoom: 19 })
  }, [mapa, caja])

  const ancho = useConsultaMedios('(min-width: 64rem)')

  return (
    <div className={cn('relative overflow-hidden rounded-md border border-border bg-card', className)}>
      <div ref={nodo} className="size-full" role="region" aria-label="Mapa Catastral Municipal" />
      
      {/* Junto a los botones de acercar (arriba a la derecha): a la izquierda flota el panel del visor. */}
      <div className="absolute right-12 top-2.5 z-10 flex max-h-[calc(50%-1rem)] flex-col items-end gap-2 overflow-y-auto lg:max-h-none lg:overflow-visible">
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

        <details open={ancho} className="rounded-sm border border-border bg-background px-3 py-2 text-sd shadow-sm">
          <summary className="cursor-pointer font-semibold lg:hidden">Capas visuales</summary>
          <fieldset>
            <legend className="sr-only text-sd font-semibold text-muted-foreground lg:not-sr-only">Capas visuales</legend>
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
        </details>
      </div>

      <div className="absolute bottom-3 left-3 hidden bg-background/90 backdrop-blur-xs border border-border rounded-sm px-3 py-1.5 text-xs text-muted-foreground shadow-sm pointer-events-none lg:block">
        Inclina el mapa para ver los volúmenes. Acércate a los lotes y haz clic para ver su información y dueño.
      </div>
    </div>
  )
}
