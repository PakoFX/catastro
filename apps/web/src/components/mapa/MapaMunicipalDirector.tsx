import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type LngLatBoundsLike, type PaddingOptions, type StyleSpecification } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { Boton3D } from '@/components/mapa/Boton3D'
import { plegarCreditos } from '@/components/mapa/creditos'
import { CENTRO, ESTILO, fuente, fuentePredios, FUENTE_PREDIOS, LIMITES, limitarAlejamiento, martin, pintarCartografia, verFondo, ZOOM, type Base } from '@/components/mapa/estilo'
import { Simbologia } from '@/components/mapa/Simbologia'
import { activarVolumen, capasVolumen, colorPorCategoria, pintarVolumen, predioEnPunto } from '@/components/mapa/vista3d'
import { useGeometria } from '@/lib/api/endpoints/mapa/mapa'
import { useConsultaMedios } from '@/lib/pantalla'
import { formatoPesos } from '@/lib/formato'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'
import { cn } from '@/lib/utils'


const ESTILO_MUNICIPAL: StyleSpecification = {
  ...ESTILO,
  sources: {
    ...ESTILO.sources,
    [FUENTE_PREDIOS]: fuentePredios,
    // #1000: valor de suelo vigente y servicios básicos de cada tramo de calle.
    valores_calle: { type: 'vector', tiles: [martin('valores_calle')], minzoom: 13, maxzoom: 20 },
  },
  layers: [
    ...ESTILO.layers.filter((l) => !l.id.startsWith('predios') && l.id !== 'seleccion'),
    // #1000: apagadas al abrir; el color lo pone `pintar` con los tokens de theme.css.
    {
      id: 'calles-valor',
      type: 'line',
      source: 'valores_calle',
      'source-layer': 'valores_calle',
      minzoom: 13,
      filter: ['has', 'valor_m2'],
      layout: { visibility: 'none', 'line-cap': 'round' },
      paint: { 'line-width': ['interpolate', ['linear'], ['zoom'], 13, 2, 18, 7] },
    },
    {
      id: 'calles-servicios',
      type: 'line',
      source: 'valores_calle',
      'source-layer': 'valores_calle',
      minzoom: 13,
      layout: { visibility: 'none', 'line-cap': 'round' },
      paint: { 'line-width': ['interpolate', ['linear'], ['zoom'], 13, 2, 18, 7] },
    },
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
      // RF-MAP-02: número de lote (caracteres 15-17 de la clave de 22) desde z18. #718: de la capa de puntos (uno por
      // lote); rotulado desde el polígono, un lote partido entre dos teselas salía con el número dos veces.
      id: 'lotes-numero',
      type: 'symbol',
      source: FUENTE_PREDIOS,
      'source-layer': 'numeros',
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

// #718: cada casilla apaga todo lo suyo y sabe en qué zoom se ve; fuera de ese rango se atenúa y lo dice.
const CAPAS = {
  regiones: { texto: 'Regiones / Zonas', capas: ['regiones', 'regiones-nombre'], desde: ZOOM.municipioHasta, hasta: ZOOM.regionesHasta },
  colonias: { texto: 'Colonias', capas: ['colonias', 'colonias-nombre'], desde: ZOOM.regionesHasta, hasta: Infinity },
  manzanas: { texto: 'Manzanas', capas: ['manzanas', 'manzanas-numero'], desde: ZOOM.manzanasDesde, hasta: Infinity },
  calles: { texto: 'Nombres de calles', capas: ['calles'], desde: 15, hasta: Infinity },
  lotes: { texto: 'Lotes / Casas', capas: ['lotes-relleno', 'lotes-linea', 'lotes-numero', 'lote-seleccionado'], desde: ZOOM.lotesDesde, hasta: Infinity },
  valores: { texto: 'Valor del suelo por calle', capas: ['calles-valor'], desde: 13, hasta: Infinity },
  servicios: { texto: 'Servicios básicos por calle', capas: ['calles-servicios'], desde: 13, hasta: Infinity },
} as const

// #1000: rangos de valor por m² (del más bajo al más alto) y cómo se nombra cada servicio.
const CORTES_VALOR = [1200, 1500, 1800, 2100]
const BASICOS = ['agua_potable', 'drenaje_sanitario', 'energia_electrica', 'pavimento']
const SERVICIO: Record<string, string> = {
  agua_potable: 'Agua potable', drenaje_sanitario: 'Drenaje', energia_electrica: 'Energía eléctrica', pavimento: 'Pavimento',
  alumbrado_publico: 'Alumbrado público', banquetas_guarniciones: 'Banquetas', recoleccion_residuos: 'Recolección de basura',
  transporte_publico: 'Transporte público', internet_telefonia: 'Internet y teléfono',
}
const pesosM2 = (n: number) => `${formatoPesos(n.toFixed(2))} por m²`

/** #1000: lo que dice el globo al tocar una calle con las capas de valor o servicios encendidas. */
function detalleCalle(p: Record<string, unknown>) {
  const div = document.createElement('div')
  div.className = 'flex flex-col gap-1 text-sd'
  const renglon = (texto: string, fuerte = false) => {
    const r = document.createElement('p')
    r.textContent = texto
    if (fuerte) r.className = 'font-semibold'
    div.append(r)
  }
  const servicios = String(p.servicios ?? '').split(',').filter(Boolean)
  renglon(`${String(p.nombre ?? 'Calle sin nombre')}${p.colonia ? `, ${String(p.colonia)}` : ''}`, true)
  renglon(typeof p.valor_m2 === 'number' ? `Valor del suelo: ${pesosM2(p.valor_m2)}` : 'Sin valor de suelo vigente')
  renglon(`Servicios básicos: ${BASICOS.filter((s) => servicios.includes(s)).length} de ${BASICOS.length}`)
  renglon(servicios.length ? `Tiene: ${servicios.map((s) => SERVICIO[s] ?? s).join(', ')}` : 'Sin servicios registrados')
  return div
}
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
  encuadre,
  margen = SIN_MARGEN,
}: {
  predioSeleccionado?: string
  onSeleccionarPredio: (uuid: string) => void
  onAcercar?: () => void
  /** #915: caja [oeste, sur, este, norte] que el mapa encuadra cuando cambia (los predios de un usuario). */
  encuadre?: readonly number[] | null
  margen?: PaddingOptions
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [base, setBase] = useState<Base>('plano')
  const [zoom, setZoom] = useState(13)
  const [capas, setCapas] = useState<Record<Capa, boolean>>({
    regiones: true,
    colonias: true,
    manzanas: true,
    calles: true,
    lotes: true,
    valores: false,
    servicios: false,
  })
  const capasActuales = useRef(capas)
  capasActuales.current = capas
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
    limitarAlejamiento(m)

    // El edificio en 3D gana al lote plano que queda detrás de él (predioEnPunto).
    m.on('click', (e) => {
      // #1000: con valor o servicios encendidos, tocar una calle dice su valor y sus servicios.
      const lineas = (['valores', 'servicios'] as const).filter((c) => capasActuales.current[c]).flatMap((c) => CAPAS[c].capas)
      const calle = lineas.length ? m.queryRenderedFeatures([[e.point.x - 5, e.point.y - 5], [e.point.x + 5, e.point.y + 5]], { layers: lineas })[0] : undefined
      if (calle) {
        new maplibregl.Popup({ maxWidth: '280px' }).setLngLat(e.lngLat).setDOMContent(detalleCalle(calle.properties)).addTo(m)
        return
      }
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
    m.on('zoomend', () => setZoom(m.getZoom()))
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
    mapa.setPaintProperty('lotes-linea', 'line-color', colorDeToken(base === 'plano' ? '--primary' : '--snd-neutro-100'))
    mapa.setPaintProperty('lote-seleccionado', 'line-color', colorDeToken('--progress'))
    // #1000: el valor, más intenso entre más alto; los servicios, rojo con 0 o 1 básicos, dorado con 2 o 3 y verde con 4.
    mapa.setPaintProperty('calles-valor', 'line-color', colorDeToken('--chart-1'))
    mapa.setPaintProperty('calles-valor', 'line-opacity', ['step', ['get', 'valor_m2'], 0.25, ...CORTES_VALOR.flatMap((c, i) => [c, 0.4 + i * 0.2])])
    mapa.setPaintProperty('calles-servicios', 'line-color', ['step', ['get', 'basicos'], colorDeToken('--error-fg'), 2, colorDeToken('--progress'), 4, colorDeToken('--chart-2')])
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

  // #915: al elegir un usuario, el mapa encuadra todos sus predios.
  const claveEncuadre = encuadre?.join(',')
  useEffect(() => {
    if (!mapa || !encuadre || encuadre.length !== 4) return
    mapa.fitBounds(encuadre as unknown as LngLatBoundsLike, { padding: 60, maxZoom: ZOOM.lotesDesde + 1 })
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solo cuando cambia la caja, no la referencia del arreglo
  }, [mapa, claveEncuadre])

  const ancho = useConsultaMedios('(min-width: 64rem)')

  return (
    <>
      <div className="relative min-h-0 overflow-hidden">
        {/* #773: los créditos (abajo a la derecha) suben por encima del botón flotante de Ayuda, que tapaba la ⓘ. */}
        <div ref={nodo} className="size-full [&_.maplibregl-ctrl-bottom-right]:mb-10" role="region" aria-label="Mapa Catastral Municipal" />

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
                  className="px-3 py-1.5 text-sd font-semibold text-muted-foreground hover:bg-accent hover:text-accent-foreground aria-pressed:bg-primary aria-pressed:text-primary-foreground"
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
              {(Object.keys(CAPAS) as Capa[]).map((c) => {
                const { desde, hasta } = CAPAS[c]
                const nota = zoom < desde ? 'se ve al acercar' : zoom >= hasta ? 'se ve al alejar' : undefined
                return (
                  <label key={c} className={cn('flex cursor-pointer items-center gap-2 py-0.5 text-xs font-medium', nota && 'text-muted-foreground')}>
                    <input
                      type="checkbox"
                      checked={capas[c]}
                      onChange={(e) => setCapas((a) => ({ ...a, [c]: e.target.checked }))}
                      className="accent-primary rounded-xs"
                    />
                    {CAPAS[c].texto}
                    {nota && <span className="font-normal">({nota})</span>}
                  </label>
                )
              })}
            </fieldset>
            {/* #1000: qué significa cada color de las capas de calles. */}
            {capas.valores && (
              <p className="mt-1 max-w-56 text-xs text-muted-foreground">
                Valor del suelo: más intenso entre más alto, de menos de {pesosM2(CORTES_VALOR[0]!)} a más de {pesosM2(CORTES_VALOR.at(-1)!)}. Toca una calle para ver su valor.
              </p>
            )}
            {capas.servicios && (
              <p className="mt-1 max-w-56 text-xs text-muted-foreground">
                Servicios básicos (agua, drenaje, luz y pavimento): rojo con 0 o 1, dorado con 2 o 3 y verde con los 4.
              </p>
            )}
          </details>
        </div>

        {/* #718 y #773: arriba de los créditos, que a su vez van arriba del botón de Ayuda; sin encimarse con ellos. */}
        <div className="pointer-events-none absolute right-3 bottom-24 hidden max-w-md rounded-sm border border-border bg-background/90 px-3 py-1.5 text-xs text-muted-foreground shadow-sm backdrop-blur-xs lg:block">
          Inclina el mapa para ver los volúmenes. Acércate a los lotes y haz clic para ver su información y dueño.
        </div>
      </div>
      <Simbologia base={base} vista="visor" />
    </>
  )
}
