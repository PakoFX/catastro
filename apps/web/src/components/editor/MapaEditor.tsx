import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type FilterSpecification, type GeoJSONSource, type LngLatBoundsLike, type PointLike, type StyleSpecification } from 'maplibre-gl'
import { ListTree, LocateFixed, MousePointer2, Pentagon } from 'lucide-react'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import {
  type GeoJSONStoreFeatures,
  TerraDraw,
  TerraDrawModeUndoRedo,
  TerraDrawPolygonMode,
  TerraDrawSelectMode,
  TerraDrawUndoRedoKeyboardShortcuts,
} from 'terra-draw'
import { TerraDrawMapLibreGLAdapter } from 'terra-draw-maplibre-gl-adapter'

import { plegarCreditos } from '@/components/mapa/creditos'
import { type Base, CENTRO, ESTILO, LIMITES, limitarAlejamiento, pintarCartografia, verFondo, ZOOM } from '@/components/mapa/estilo'
import { Button } from '@/components/ui/button'
import { entorno } from '@/lib/entorno'
import { redondearVertice, type Vertice } from '@/lib/ordenes'
import { Simbologia } from '@/components/mapa/Simbologia'
import { colorDeToken, hexDeToken, useTemaOscuro } from '@/lib/tema'

const SIN_MANZANA: FilterSpecification = ['==', ['id'], -1]
const deManzana = (id?: string | number): FilterSpecification => (id === undefined ? SIN_MANZANA : ['==', ['id'], id])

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
    // El satelital se queda: con la foto se ubica el terreno al trazar (el botón Plano/Satelital lo enciende).
    ...ESTILO.layers.filter((l) => !l.id.startsWith('predios') && l.id !== 'seleccion'),
    // La manzana bajo el cursor y la que recibe el trazo se iluminan: se ve dónde empieza y acaba cada una.
    { id: 'manzana-cursor', type: 'fill', source: 'manzanas', 'source-layer': 'manzanas', filter: SIN_MANZANA, paint: { 'fill-opacity': 0.1 } },
    { id: 'manzana-destino', type: 'fill', source: 'manzanas', 'source-layer': 'manzanas', filter: SIN_MANZANA, paint: { 'fill-opacity': 0.16 } },
    { id: 'manzana-destino-borde', type: 'line', source: 'manzanas', 'source-layer': 'manzanas', filter: SIN_MANZANA, paint: { 'line-width': 4 } },
    // #490: contorno de la región donde va la manzana propuesta; la manzana no puede salirse de él.
    { id: 'region-destino', type: 'line', source: 'regiones', 'source-layer': 'regiones', filter: SIN_MANZANA, paint: { 'line-width': 3, 'line-dasharray': [3, 2] } },
    { id: 'existentes', type: 'line', source: 'existentes', 'source-layer': 'predios', minzoom: ZOOM.lotesDesde, paint: { 'line-width': 1, 'line-opacity': 0.6 } },
    // Predios de la propia orden (los que se fusionan, la madre): guía punteada.
    { id: 'referencia', type: 'line', source: 'referencia', paint: { 'line-width': 2, 'line-dasharray': [2, 2] } },
  ],
}

type Modo = 'select' | 'polygon'

/** Lleva el mapa a los polígonos dados. False si no hay ninguno. */
function encuadrar(mapa: maplibregl.Map, poligonos: Vertice[][], duracion: number) {
  const puntos = poligonos.flat()
  if (!puntos.length) return false
  const b = puntos.reduce((a, v) => a.extend(v), new maplibregl.LngLatBounds(puntos[0], puntos[0]))
  mapa.fitBounds(b, { padding: 120, maxZoom: 19, duration: duracion })
  return true
}
const redondear = (n: number) => Math.round(n * 1e7) / 1e7
const anilloDe = (f?: GeoJSONStoreFeatures): Vertice[] =>
  f?.geometry.type === 'Polygon' ? (f.geometry.coordinates[0] ?? []).slice(0, -1).map(([x = 0, y = 0]) => [redondear(x), redondear(y)]) : []
const poligonosDe = (d: TerraDraw) => d.getSnapshot().filter((f) => f.geometry.type === 'Polygon')
const cerrado = (a: Vertice[]) => [[...a, a[0]!].map(redondearVertice)]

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
  punto,
  manzana,
  cercana,
  onCentro,
  region,
  onDeshacer,
  children,
}: {
  lotes: Vertice[][]
  onCambiar: (l: Vertice[][]) => void
  maximo: number
  referencia: Vertice[][]
  editable: boolean
  caja?: number[] | null
  punto?: number[] | null
  /** Número de la manzana que dio la validación; se ilumina en el mapa. */
  manzana?: string | null
  /** Id (de las teselas) de la manzana más cercana al punto del ciudadano; se ilumina mientras la validación no dé otra. */
  cercana?: number | null
  /** #490: centro de lo que se ve, al cargar y cada vez que el mapa termina de moverse. */
  onCentro?: (centro: Vertice) => void
  /** #490: id de la región (teselas `regiones`) cuyo contorno se dibuja mientras se traza una manzana propuesta. */
  region?: number | null
  /** Ctrl+Z (⌘Z) fuera de un trazo en curso y fuera de un campo: deshace el último cambio del trazo. */
  onDeshacer?: () => void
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
  const avisarCentro = useRef(onCentro)
  avisarCentro.current = onCentro
  const encuadrado = useRef(false)
  /** #524: los lotes cambiaron por fuera del dibujo (la tabla, descartar o el servidor), no con el ratón. */
  const cambioDeFuera = useRef(false)
  /** Mientras el dibujo se rehace con lo que dicen `lotes`, sus borrados no son del usuario. */
  const sincronizando = useRef(false)
  const [base, setBase] = useState<Base>('plano')
  const [verSimbologia, setVerSimbologia] = useState(false)

  useEffect(() => {
    const m = new maplibregl.Map({ container: nodo.current!, style: ESTILO_EDITOR, center: CENTRO, zoom: 17, ...LIMITES, attributionControl: { compact: true } })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    plegarCreditos(m)
    limitarAlejamiento(m)
    let d: TerraDraw | undefined
    // #572: el editor se arma con el estilo, no con «load». «load» espera a que se dibujen todas las teselas; con una red
    // lenta, o con el WebGL por software del CI atorado, no llegaba, y faltaban el punto del ciudadano, el dibujo y el
    // encuadre. Los marcadores y fitBounds no necesitan que el mapa ya se haya dibujado.
    m.once('style.load', () => {
      const c = caja.current
      if (c?.length === 4) m.fitBounds(c as LngLatBoundsLike, { padding: 40, duration: 0 })
      const centro = () => {
        const { lng, lat } = m.getCenter()
        avisarCentro.current?.([lng, lat])
      }
      centro()
      m.on('moveend', centro)
      const color = hexDeToken('--primary')
      let bajoCursor: string | number | undefined
      m.on('mousemove', (e) => {
        const id = m.queryRenderedFeatures(e.point, { layers: ['plano-manzanas'] })[0]?.id
        if (id === bajoCursor) return
        bajoCursor = id
        m.setFilter('manzana-cursor', deManzana(id))
      })
      m.on('mouseout', () => {
        bajoCursor = undefined
        m.setFilter('manzana-cursor', SIN_MANZANA)
      })
      d = new TerraDraw({
        adapter: new TerraDrawMapLibreGLAdapter({ map: m }),
        // Mientras se traza, Retroceso o Ctrl+Z (⌘Z) quitan el último punto en vez de cancelar todo el trazo.
        undoRedo: {
          modeLevel: new TerraDrawModeUndoRedo(),
          keyboardShortcuts: new TerraDrawUndoRedoKeyboardShortcuts({
            undo: [
              { key: 'Backspace', heldKeys: [] },
              { key: 'z', heldKeys: ['control'] },
              { key: 'z', heldKeys: ['meta'] },
            ],
            redo: [
              { key: 'z', heldKeys: ['control', 'shift'] },
              { key: 'z', heldKeys: ['meta', 'shift'] },
            ],
          }),
        },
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
      // Supr sobre el polígono seleccionado lo borra sin «finish»: sin esto el mapa quedaba vacío y la tabla, el área y
      // el envío seguían con el trazo borrado.
      d.on('change', (_ids, tipo) => {
        if (tipo !== 'delete' || sincronizando.current || d!.getModeState() === 'drawing') return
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

  useEffect(() => {
    if (!mapa || punto?.length !== 2) return
    const [lng, lat] = punto
    if (lng === undefined || lat === undefined) return
    const marcador = new maplibregl.Marker({ color: colorDeToken('--progress') }).setLngLat([lng, lat]).addTo(mapa)
    marcador.getElement().setAttribute('aria-label', 'Punto declarado por el ciudadano')
    return () => {
      marcador.remove()
    }
  }, [mapa, punto])

  // Lo que digan `lotes` (tabla, descartar, servidor) se refleja en el dibujo.
  useEffect(() => {
    if (!dibujo) return
    if (JSON.stringify(poligonosDe(dibujo).map(anilloDe)) === JSON.stringify(lotes)) return
    cambioDeFuera.current = true
    sincronizando.current = true
    try {
      dibujo.clear()
      const completos = lotes.filter((l) => l.length >= 3)
      if (completos.length)
        dibujo.addFeatures(completos.map((l) => ({ type: 'Feature', geometry: { type: 'Polygon', coordinates: cerrado(l) }, properties: { mode: 'polygon' } })))
    } finally {
      sincronizando.current = false
    }
  }, [dibujo, lotes])

  // La referencia se pinta siempre; el primer trazo o referencia que llega centra el mapa.
  useEffect(() => {
    if (!mapa) return
    const features = referencia.filter((a) => a.length >= 3).map((a) => ({ type: 'Feature' as const, properties: {}, geometry: { type: 'Polygon' as const, coordinates: cerrado(a) } }))
    ;(mapa.getSource('referencia') as GeoJSONSource).setData({ type: 'FeatureCollection', features })
    const encuadrarYa = (puntos: Vertice[]) =>
      mapa.fitBounds(
        puntos.reduce((a, v) => a.extend(v), new maplibregl.LngLatBounds(puntos[0], puntos[0])),
        { padding: 120, maxZoom: 19, duration: 0 },
      )
    const puntos = [...lotes, ...referencia].flat()
    if (!encuadrado.current) {
      if (!puntos.length) return
      encuadrado.current = true
      const deFuera = cambioDeFuera.current
      cambioDeFuera.current = false
      // El primer trazo dibujado con el ratón ya está a la vista: encuadrarlo hacía brincar el zoom a media tarea.
      if (deFuera || referencia.length) encuadrarYa(puntos)
      return
    }
    // #524: si los vértices llegaron de la tabla y el trazo quedó fuera de la vista o tan chico que no se ve, se encuadra.
    // Lo que se dibuja con el ratón ya está a la vista, así que dibujar no mueve el mapa.
    if (!cambioDeFuera.current) return
    cambioDeFuera.current = false
    const trazo = lotes.filter((l) => l.length >= 3).flat()
    if (!trazo.length) return
    const vista = mapa.getBounds()
    const enPantalla = trazo.map((v) => mapa.project(v))
    const lado = Math.max(
      Math.max(...enPantalla.map((p) => p.x)) - Math.min(...enPantalla.map((p) => p.x)),
      Math.max(...enPantalla.map((p) => p.y)) - Math.min(...enPantalla.map((p) => p.y)),
    )
    if (trazo.some((v) => !vista.contains(v)) || lado < 24) encuadrarYa(trazo)
  }, [mapa, lotes, referencia])

  useEffect(() => dibujo?.setMode(editable ? modo : 'static'), [dibujo, editable, modo])

  const deshacer = useRef(onDeshacer)
  deshacer.current = onDeshacer
  useEffect(() => {
    if (!dibujo || !editable) return
    const tecla = (e: KeyboardEvent) => {
      if (e.key.toLowerCase() !== 'z' || e.shiftKey || !(e.ctrlKey || e.metaKey)) return
      // Un campo deshace su propio texto, y un trazo en curso lo maneja Terra Draw (quita el último punto).
      if (e.target instanceof HTMLElement && e.target.closest('input, textarea, [contenteditable="true"]')) return
      if (dibujo.getModeState() === 'drawing' || !deshacer.current) return
      e.preventDefault()
      deshacer.current()
    }
    window.addEventListener('keydown', tecla)
    return () => window.removeEventListener('keydown', tecla)
  }, [dibujo, editable])

  // Manzana destino: la que dio la validación (RF-EDI-03), buscada por su número entre las teselas
  // pintadas bajo el trazo. Así el mapa nunca ilumina otra distinta de la que acepta la API.
  useEffect(() => {
    if (!mapa) return
    const lote = lotes.find((l) => l.length >= 3)
    const buscar = () => {
      let id: string | number | undefined
      if (lote && manzana) {
        const puntos = lote.map((v) => mapa.project(v))
        const caja: [PointLike, PointLike] = [
          [Math.min(...puntos.map((p) => p.x)), Math.min(...puntos.map((p) => p.y))],
          [Math.max(...puntos.map((p) => p.x)), Math.max(...puntos.map((p) => p.y))],
        ]
        id = mapa.queryRenderedFeatures(caja, { layers: ['plano-manzanas'] }).find((f) => String(f.properties.numero) === manzana)?.id
      }
      // Sin manzana validada, la más cercana al punto del ciudadano orienta el trazo.
      if (id === undefined && !manzana && cercana != null) id = cercana
      mapa.setFilter('manzana-destino', deManzana(id))
      mapa.setFilter('manzana-destino-borde', deManzana(id))
    }
    buscar()
    mapa.on('idle', buscar)
    return () => {
      mapa.off('idle', buscar)
    }
  }, [mapa, lotes, manzana, cercana])

  useEffect(() => {
    mapa?.setFilter('region-destino', region == null ? SIN_MANZANA : ['==', ['id'], region])
  }, [mapa, region])

  // Colores del tema (tokens de theme.css), como en MapaPredios.
  useEffect(() => {
    if (!mapa) return
    verFondo(mapa, base)
    // El relleno de las manzanas sigue presente (transparente) sobre la foto: con él se ilumina la manzana
    // bajo el cursor y se encuentra la manzana destino.
    mapa.setLayoutProperty('plano-manzanas', 'visibility', 'visible')
    mapa.setPaintProperty('plano-manzanas', 'fill-opacity', base === 'plano' ? 1 : 0)
    pintarCartografia(mapa, base)
    // Al trazar, la colonia no cruza el lote: se ve de lejos y se oculta donde empiezan las manzanas.
    mapa.setLayerZoomRange('colonias', ZOOM.regionesHasta, ZOOM.manzanasDesde)
    // Sobre la foto, los predios existentes van en claro, como las manzanas.
    mapa.setPaintProperty('existentes', 'line-color', colorDeToken(base === 'plano' ? '--muted-foreground' : '--snd-neutro-100'))
    // En el editor el contorno de la manzana manda sobre los lotes: más grueso y desde antes.
    mapa.setPaintProperty('manzanas', 'line-width', ['interpolate', ['linear'], ['zoom'], 15, 1.5, 18, 3])
    mapa.setPaintProperty('manzanas', 'line-opacity', 1)
    mapa.setLayerZoomRange('manzanas', 14, 24)
    for (const id of ['manzana-cursor', 'manzana-destino']) mapa.setPaintProperty(id, 'fill-color', colorDeToken('--primary'))
    mapa.setPaintProperty('manzana-destino-borde', 'line-color', colorDeToken('--primary'))
    mapa.setPaintProperty('referencia', 'line-color', colorDeToken('--progress'))
    mapa.setPaintProperty('region-destino', 'line-color', colorDeToken('--destructive'))
  }, [mapa, oscuro, base])

  return (
    <section className="relative min-h-[420px] overflow-hidden rounded-md border border-border lg:h-full">
      <div className="absolute inset-0">
        {/* MapLibre pone `position: relative` a su contenedor; por eso va dentro de la capa absoluta. */}
        <div className="absolute inset-0">
          <div
            ref={nodo}
            className="size-full"
            role="region"
            aria-label="Mapa del trazo. La tabla de vértices a un lado tiene la misma información y se puede editar."
          />
        </div>
        {/*
          #649: herramientas, encuadre y fondo van en un renglón que deja libre la columna de los botones de acercar;
          si no caben, el fondo baja. El aviso de la orden (`children`) va en su propio renglón y nunca queda debajo.
          Lo vacío del área deja pasar los clics al mapa.
        */}
        <div className="pointer-events-none relative mt-2.5 mr-12 ml-4 flex flex-col items-start gap-3">
          <div className="flex w-full flex-wrap items-center gap-3 *:pointer-events-auto">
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
            {mapa && (lotes.some((l) => l.length) || referencia.length > 0) && (
              <Button
                variant="outline"
                size="icon"
                aria-label="Ver el trazado"
                title="Ver el trazado"
                onClick={() => encuadrar(mapa, lotes.some((l) => l.length) ? lotes : referencia, matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 400)}
                className="size-11 bg-card shadow-md"
              >
                <LocateFixed aria-hidden />
              </Button>
            )}
            <Button
              variant="outline"
              size="icon"
              aria-label="Simbología"
              title="Simbología"
              aria-expanded={verSimbologia}
              aria-controls="simbologia-editor"
              onClick={() => setVerSimbologia((v) => !v)}
              className="size-11 bg-card shadow-md aria-expanded:bg-primary aria-expanded:text-primary-foreground"
            >
              <ListTree aria-hidden />
            </Button>
            <div role="group" aria-label="Fondo del mapa" className="ml-auto flex overflow-hidden rounded-sm border border-border bg-background shadow-sm">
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
          {/* El aviso de la orden solo informa: los clics pasan al mapa (en teléfono queda sobre el área de trazo). */}
          <div>{children}</div>
          {/* La simbología flota sobre el mapa para no quitarle alto; se abre con su botón. */}
          {verSimbologia && (
            <div id="simbologia-editor" className="pointer-events-auto">
              <Simbologia base={base} vista="editor" className="flex-col items-start rounded-md border border-border bg-card p-2 shadow-md" />
            </div>
          )}
        </div>
        {editable && (
          <p className="pointer-events-none absolute right-12 bottom-2 left-2 w-fit max-w-[calc(100%-4rem)] rounded-md bg-card/90 px-3 py-1.5 text-sd text-muted-foreground shadow-sm">
            {modo === 'polygon'
              ? 'Clic en cada esquina (al menos 3); clic en el primer punto o doble clic cierra. Retroceso quita el último punto; Esc cancela.'
              : 'Arrastra un vértice para moverlo; clic derecho lo quita. Supr borra el polígono elegido. Ctrl+Z deshace.'}
          </p>
        )}
      </div>
    </section>
  )
}
