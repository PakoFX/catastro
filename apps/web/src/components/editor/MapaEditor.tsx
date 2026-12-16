import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl, { type FilterSpecification, type GeoJSONSource, type LngLatBoundsLike, type PointLike, type StyleSpecification } from 'maplibre-gl'
import { LocateFixed, MousePointer2, Pentagon, Scissors } from 'lucide-react'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import {
  type GeoJSONStoreFeatures,
  TerraDraw,
  TerraDrawLineStringMode,
  TerraDrawModeUndoRedo,
  TerraDrawPolygonMode,
  TerraDrawSelectMode,
  TerraDrawUndoRedoKeyboardShortcuts,
} from 'terra-draw'
import { TerraDrawMapLibreGLAdapter } from 'terra-draw-maplibre-gl-adapter'

import { type Base, CENTRO, ESTILO, fuente, LIMITES, limitarAlejamiento, pintarCartografia, verFondo, ZOOM } from '@/components/mapa/estilo'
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
    {
      id: 'referencia-etiqueta',
      type: 'symbol',
      source: 'referencia',
      filter: ['has', 'etiqueta'],
      layout: { 'text-field': ['get', 'etiqueta'], 'text-font': fuente, 'text-size': 12 },
      paint: { 'text-halo-width': 1.5 },
    },
  ],
}

type Modo = 'select' | 'polygon' | 'linestring'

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
  etiquetasReferencia,
  rotuloReferencia,
  editable,
  caja: cajaColonia,
  punto,
  manzana,
  cercana,
  onCentro,
  region,
  onDeshacer,
  onCortar,
  children,
}: {
  lotes: Vertice[][]
  onCambiar: (l: Vertice[][]) => void
  maximo: number
  referencia: Vertice[][]
  /** Rótulo opcional por cada contorno de `referencia` (p. ej. «Lote 049» en fusión). */
  etiquetasReferencia?: (string | undefined)[]
  /** Texto de la entrada «Referencia» en la simbología del editor. */
  rotuloReferencia?: string
  editable: boolean
  caja?: number[] | null
  punto?: number[] | null
  /** Número de la manzana que dio la validación; se ilumina en el mapa. */
  manzana?: string | null
  /** Id (de las teselas) de la manzana más cercana al punto del ciudadano; se ilumina mientras la validación no dé otra. */
  cercana?: number | null
  /** #490: centro de lo que se ve, al cargar y cada vez que el mapa termina de moverse. */
  onCentro?: (centro: Vertice) => void
  /** #490: id de la región (teselas `regiones`) cuyo contorno se dibuja. Sin lote de referencia se muestran todas hasta elegir una. */
  region?: number | 'todas' | null
  /** Ctrl+Z (⌘Z) fuera de un trazo en curso y fuera de un campo: deshace el último cambio del trazo. */
  onDeshacer?: () => void
  /** Subdivisión: la herramienta «Cortar» traza una línea y la entrega aquí para partir los lotes que cruza. */
  onCortar?: (linea: Vertice[]) => void
  children?: ReactNode
}) {
  const nodo = useRef<HTMLDivElement>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [dibujo, setDibujo] = useState<TerraDraw>()
  const [modo, setModo] = useState<Modo>('select')
  const oscuro = useTemaOscuro()
  const avisar = useRef(onCambiar)
  avisar.current = onCambiar
  const cortar = useRef(onCortar)
  cortar.current = onCortar
  // Subdivisión: los lotes solo cambian con las tijeras (o la tabla); no se arrastran ni se borran con Supr.
  const soloCortes = useRef(!!onCortar)
  /** Línea de corte terminada que espera «Aplicar corte»: mientras, sus vértices se arrastran. */
  const [corte, setCorte] = useState<string | number>()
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

  useEffect(() => {
    const m = new maplibregl.Map({ container: nodo.current!, style: ESTILO_EDITOR, center: CENTRO, zoom: 17, ...LIMITES, attributionControl: false })
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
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
          // La línea de corte no es un lote: al terminarla se borra y se entrega a `onCortar`.
          new TerraDrawLineStringMode({ styles: { lineStringColor: color, lineStringWidth: 3 } }),
          new TerraDrawPolygonMode({ styles: { fillColor: color, outlineColor: color, fillOpacity: 0.25, outlineWidth: 2 } }),
          new TerraDrawSelectMode({
            flags: {
              polygon: soloCortes.current ? {} : { feature: { draggable: true, coordinates: { draggable: true, midpoints: true, deletable: true } } },
              linestring: { feature: { draggable: true, coordinates: { draggable: true, midpoints: true, deletable: true } } },
            },
            ...(soloCortes.current && { keyEvents: { deselect: 'Escape', delete: null, rotate: null, scale: null } }),
            styles: { selectedPolygonColor: color, selectedPolygonOutlineColor: color, selectedPolygonFillOpacity: 0.25, selectedLineStringColor: color, selectedLineStringWidth: 3 },
          }),
        ],
      })
      d.start()
      d.on('finish', (id) => {
        // La línea de corte no corta al terminarla: se queda marcada y elegida para ajustar sus vértices con el ratón.
        if (d!.getSnapshot().some((f) => f.id === id && f.geometry.type === 'LineString')) {
          setCorte(id)
          setModo('select')
          return
        }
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
    const features = referencia
      .map((anillo, i) => ({ anillo, etiqueta: etiquetasReferencia?.[i] }))
      .filter((r) => r.anillo.length >= 3)
      .map(({ anillo, etiqueta }) => {
        const properties: Record<string, string> = etiqueta ? { etiqueta } : {}
        return {
          type: 'Feature' as const,
          properties,
          geometry: { type: 'Polygon' as const, coordinates: cerrado(anillo) },
        }
      })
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
  }, [mapa, lotes, referencia, etiquetasReferencia])

  useEffect(() => dibujo?.setMode(editable ? modo : 'static'), [dibujo, editable, modo])
  // Ya en «seleccionar», la línea de corte pendiente queda elegida: sus vértices se arrastran y se agregan.
  useEffect(() => {
    if (dibujo && editable && corte !== undefined && modo === 'select') dibujo.selectFeature(corte)
  }, [dibujo, editable, corte, modo])

  const lineaPendiente = () => (corte === undefined ? undefined : dibujo?.getSnapshot().find((f) => f.id === corte && f.geometry.type === 'LineString'))
  const descartarCorte = () => {
    if (lineaPendiente()) dibujo?.removeFeatures([corte!])
    setCorte(undefined)
  }
  const aplicarCorte = () => {
    const linea = lineaPendiente()
    descartarCorte()
    if (linea) cortar.current?.((linea.geometry.coordinates as number[][]).map(([x = 0, y = 0]) => [x, y] as Vertice))
  }
  const teclasCorte = useRef({ aplicarCorte, descartarCorte })
  teclasCorte.current = { aplicarCorte, descartarCorte }
  // Enter aplica el corte pendiente y Esc lo descarta (fuera de los campos de la tabla).
  useEffect(() => {
    if (corte === undefined) return
    const tecla = (e: KeyboardEvent) => {
      if (e.target instanceof HTMLElement && e.target.closest('input, textarea, button, [contenteditable="true"]')) return
      if (e.key === 'Enter') (e.preventDefault(), teclasCorte.current.aplicarCorte())
      else if (e.key === 'Escape') teclasCorte.current.descartarCorte()
    }
    window.addEventListener('keydown', tecla)
    return () => window.removeEventListener('keydown', tecla)
  }, [corte])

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
    mapa?.setFilter('region-destino', region === 'todas' ? null : region == null ? SIN_MANZANA : ['==', ['id'], region])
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
    const satelite = base === 'satelite'
    mapa.setPaintProperty('referencia', 'line-color', colorDeToken('--progress'))
    mapa.setPaintProperty('referencia-etiqueta', 'text-color', colorDeToken(satelite ? '--snd-neutro-100' : '--foreground'))
    mapa.setPaintProperty('referencia-etiqueta', 'text-halo-color', colorDeToken(satelite ? '--snd-neutro-800' : '--background'))
    mapa.setPaintProperty('region-destino', 'line-color', colorDeToken('--destructive'))
  }, [mapa, oscuro, base])

  return (
    // El mapa llena lo que hay; la simbología y la fuente van en una barra fija abajo, sin tapar el trazo.
    <section className="flex min-h-[420px] flex-col overflow-hidden rounded-md border border-border lg:h-full lg:min-h-0">
      <div className="relative min-h-0 flex-1">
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
                <Button variant={modo === 'select' ? 'default' : 'ghost'} size="icon" aria-label="Seleccionar" title="Arrastra un vértice para moverlo; clic derecho lo quita. Supr borra el polígono elegido. Ctrl+Z deshace." aria-pressed={modo === 'select'} onClick={() => setModo('select')} className="size-11">
                  <MousePointer2 aria-hidden />
                </Button>
                {!onCortar && <Button variant={modo === 'polygon' ? 'default' : 'ghost'} size="icon" aria-label="Trazar polígono" title="Clic en cada esquina (al menos 3); clic en el primer punto o doble clic cierra. Retroceso quita el último punto; Esc cancela." aria-pressed={modo === 'polygon'} onClick={() => setModo('polygon')} className="size-11">
                  <Pentagon aria-hidden />
                </Button>}
                {onCortar && (
                  <Button variant={modo === 'linestring' ? 'default' : 'ghost'} size="icon" aria-label="Cortar lote" title="Cortar: empieza fuera del lote, marca las esquinas que quieras y termina fuera del otro lado con Enter o doble clic. La línea se queda para ajustarla con el ratón; Enter otra vez o «Aplicar corte» parte el lote." aria-pressed={modo === 'linestring'} onClick={() => (descartarCorte(), setModo('linestring'))} className="size-11">
                    <Scissors aria-hidden />
                  </Button>
                )}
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
        </div>
      </div>
      {corte !== undefined && (
        // La línea marcada espera: se ajusta con el ratón y se aplica aquí o con Enter.
        <div role="group" aria-label="Corte pendiente" className="flex flex-wrap items-center justify-center gap-2 border-t border-border bg-card px-3 py-2">
          <p className="text-sd">Ajusta la línea arrastrando sus vértices.</p>
          <Button size="sm" onClick={aplicarCorte}><Scissors aria-hidden /> Aplicar corte (Enter)</Button>
          <Button size="sm" variant="outline" onClick={descartarCorte}>Descartar línea (Esc)</Button>
        </div>
      )}
      <div className="flex flex-wrap items-center justify-center gap-x-4 border-t border-border bg-background">
        <Simbologia base={base} vista="editor" rotuloReferencia={rotuloReferencia} />
        {/* Los créditos de MapLibre tapaban el trazo; la fuente se queda, chica, en la barra. */}
        <p className="px-2 py-1 text-xs text-muted-foreground">Fuente: INEGI, Marco Geoestadístico 2025 · © OpenStreetMap</p>
      </div>
    </section>
  )
}
