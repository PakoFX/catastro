import type maplibregl from 'maplibre-gl'
import type { StyleSpecification } from 'maplibre-gl'

import { entorno } from '@/lib/entorno'
import { colorDeToken } from '@/lib/tema'

import { zoomMinimo } from './alejamiento'

// Centro del levantamiento catastral (db/predios_coatza_poligonos.geojson). Sin predios, el mapa abre aquí.
export const CENTRO: [number, number] = [-94.4706, 18.1447]
/** #866: extensión de todas las colonias del padrón (cartografía de INEGI), para abrir los mapas por colonia completos. */
export const COLONIAS: [[number, number], [number, number]] = [[-94.603, 18.075], [-94.257, 18.191]]
/**
 * #912: no se arrastra fuera del municipio. El polígono del municipio es todo lo de INEGI con ~1 km de margen
 * (`Datagen/Reales.cs`: -94.612, 18.066, -94.248, 18.201); aquí ~500 m más. El `minZoom` fijo es solo el piso
 * antes de medir el contenedor: `limitarAlejamiento` lo sube según el tamaño del mapa.
 */
export const LIMITES = { maxBounds: [[-94.617, 18.061], [-94.243, 18.206]] as [[number, number], [number, number]], minZoom: 11 }

/**
 * #912: al máximo alejamiento la mancha urbana cubre todo el mapa. Tope en `ZOOM.municipioHasta` para que el límite
 * municipal se siga viendo en pantallas grandes. Se recalcula si cambia el contenedor (girar el teléfono, el panel).
 */
export function limitarAlejamiento(m: maplibregl.Map) {
  const ajustar = () => {
    const c = m.getContainer()
    if (c.clientWidth && c.clientHeight) m.setMinZoom(zoomMinimo(c.clientWidth, c.clientHeight, LIMITES.minZoom, ZOOM.municipioHasta))
  }
  ajustar()
  m.on('resize', ajustar)
}
/** Teselas filtradas por RLS. Plano pinta cuerpos y Satelital piezas, ambos desde z13. */
const teselasPredios = (base: Base) => {
  const fondo = base === 'satelite' ? 'satelital' : 'plano'
  return new URL(`${entorno.VITE_API_URL}/api/v1/tiles/predios/{z}/{x}/{y}.mvt?fondo=${fondo}`, location.origin)
    .href.replace(/%7B/g, '{').replace(/%7D/g, '}')
}
export const FUENTE_PREDIOS = 'mvtPredios'
export const ZOOM_3D = { cuerpos: 13, partes: 13 } as const
export const fuentePredios: maplibregl.VectorSourceSpecification = {
  type: 'vector', tiles: [teselasPredios('plano')], minzoom: ZOOM_3D.cuerpos, maxzoom: 20,
}
export const martin = (capa: string) => new URL(`${entorno.VITE_MARTIN_URL}/${capa}/{z}/{x}/{y}`, location.origin).href.replace(/%7B/g, '{').replace(/%7D/g, '}')

// Fondos: el plano es propio (manzanas y calles de INEGI servidas por Martin); el plano de Esri se quitó
// porque sus calles van corridas 4-7 m respecto a INEGI y al levantamiento. Satelital de Esri como
// alternativa: INEGI se ajusta a las calles de OpenStreetMap (`make ajustar`) para que cuadre con él.
const esri = (servicio: string): maplibregl.RasterSourceSpecification => ({
  type: 'raster',
  tileSize: 256,
  tiles: [`https://server.arcgisonline.com/ArcGIS/rest/services/${servicio}/MapServer/tile/{z}/{y}/{x}`],
  attribution: '© Esri, OpenStreetMap y colaboradores',
  // En Coatzacoalcos Esri tiene foto hasta z18; en z19 responde «Map data not yet available».
  // Con el tope en 18 el mapa amplía la última foto buena al acercarse más.
  maxzoom: 18,
})

export const fuente = ['Open Sans Semibold']

/**
 * RF-MAP-02: de lo grande a lo chico según el zoom, un nivel a la vez, para no saturar el mapa ni
 * pedir teselas de más: municipio hasta 12.5 → regiones (AGEB) hasta 14 → nombres de colonias hasta 15.5 →
 * manzanas, con su número desde 16.5 → lotes desde 16.5 (las teselas de predios de la API, ERS
 * §10.1) con su número desde 18. Los predios propios (GeoJSON, pocos) se ven siempre.
 */
export const ZOOM = { municipioHasta: 12.5, regionesHasta: 14, manzanasDesde: 15.5, numeroManzana: 15.5, lotesDesde: 16.5, numeroLote: 18 }

export const ESTILO: StyleSpecification = {
  version: 8,
  light: { anchor: 'map', position: [1.5, 215, 40], intensity: 0.48 },
  glyphs: 'https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf',
  sources: {
    satelite: esri('World_Imagery'),
    municipio: { type: 'vector', tiles: [martin('municipio')], minzoom: 10, maxzoom: 13 },
    regiones: { type: 'vector', tiles: [martin('regiones')], minzoom: 12, maxzoom: 20 },
    colonias: {
      type: 'vector',
      tiles: [martin('colonias')],
      minzoom: 10,
      maxzoom: 20,
      // Contornos, nombres y CP de la Base Geográfica Digital del INE; las orillas, de localidades y DENUE del INEGI.
      attribution: 'Colonias: INE e INEGI',
    },
    etiquetas: { type: 'vector', tiles: [martin('etiquetas')], minzoom: 10, maxzoom: 20 },
    manzanas: {
      type: 'vector',
      tiles: [martin('manzanas')],
      minzoom: 12,
      maxzoom: 20,
      attribution:
        'Fuente: INEGI, Marco Geoestadístico 2025, ajustado a © colaboradores de OpenStreetMap (openstreetmap.org/copyright)',
    },
    calles: { type: 'vector', tiles: [martin('calles')], minzoom: 12, maxzoom: 20 },
    predios: { type: 'geojson', data: { type: 'FeatureCollection', features: [] } },
  },
  layers: [
    { id: 'fondo', type: 'background' },
    // Plano propio: las calles son el hueco entre manzanas, con su eje de INEGI más ancho al acercarse.
    { id: 'plano-manzanas', type: 'fill', source: 'manzanas', 'source-layer': 'manzanas' },
    {
      id: 'plano-calles',
      type: 'line',
      source: 'calles',
      'source-layer': 'calles',
      minzoom: 13,
      layout: { 'line-cap': 'round', 'line-join': 'round' },
      paint: { 'line-width': ['interpolate', ['exponential', 2], ['zoom'], 13, 1, 17, 7, 20, 40] },
    },
    { id: 'satelite', type: 'raster', source: 'satelite', layout: { visibility: 'none' } },
    { id: 'municipio', type: 'line', source: 'municipio', 'source-layer': 'municipio', maxzoom: ZOOM.municipioHasta, paint: { 'line-width': 2.5 } },
    {
      id: 'municipio-nombre',
      type: 'symbol',
      source: 'etiquetas',
      'source-layer': 'etiquetas',
      filter: ['==', ['get', 'tipo'], 'municipio'],
      maxzoom: ZOOM.municipioHasta,
      layout: { 'text-field': ['get', 'nombre'], 'text-font': fuente, 'text-size': 18, 'text-transform': 'uppercase', 'text-letter-spacing': 0.1 },
      paint: { 'text-halo-width': 2 },
    },
    {
      id: 'regiones',
      type: 'line',
      source: 'regiones',
      'source-layer': 'regiones',
      minzoom: ZOOM.municipioHasta,
      maxzoom: ZOOM.regionesHasta,
      paint: { 'line-width': 2 },
    },
    {
      id: 'regiones-nombre',
      type: 'symbol',
      source: 'etiquetas',
      'source-layer': 'etiquetas',
      filter: ['==', ['get', 'tipo'], 'region'],
      minzoom: ZOOM.municipioHasta,
      maxzoom: ZOOM.regionesHasta,
      layout: { 'text-field': ['get', 'nombre'], 'text-font': fuente, 'text-size': 12 },
      paint: { 'text-halo-width': 1.5 },
    },
    {
      id: 'colonias',
      type: 'line',
      source: 'colonias',
      'source-layer': 'colonias',
      minzoom: ZOOM.regionesHasta,
      paint: { 'line-width': ['step', ['zoom'], 3, ZOOM.manzanasDesde, 2], 'line-dasharray': [3, 2] },
    },
    {
      id: 'colonias-nombre',
      type: 'symbol',
      source: 'etiquetas',
      'source-layer': 'etiquetas',
      filter: ['==', ['get', 'tipo'], 'colonia'],
      minzoom: ZOOM.regionesHasta,
      maxzoom: ZOOM.manzanasDesde,
      layout: { 'text-field': ['get', 'nombre'], 'text-font': fuente, 'text-size': 13, 'text-transform': 'uppercase', 'text-letter-spacing': 0.05 },
      paint: { 'text-halo-width': 1.5 },
    },
    { id: 'manzanas', type: 'line', source: 'manzanas', 'source-layer': 'manzanas', minzoom: ZOOM.manzanasDesde, paint: { 'line-width': 1.5, 'line-opacity': 0.8 } },
    {
      id: 'manzanas-numero',
      type: 'symbol',
      source: 'manzanas',
      'source-layer': 'manzanas',
      minzoom: ZOOM.numeroManzana,
      layout: { 'text-field': ['concat', 'Mz ', ['get', 'numero']], 'text-font': fuente, 'text-size': 11 },
      paint: { 'text-halo-width': 1.5 },
    },
    {
      id: 'calles',
      type: 'symbol',
      source: 'calles',
      'source-layer': 'calles',
      minzoom: 15,
      layout: { 'symbol-placement': 'line', 'text-field': ['get', 'nombre'], 'text-font': fuente, 'text-size': 12 },
      paint: { 'text-halo-width': 1.5 },
    },
    { id: 'predios', type: 'fill', source: 'predios', paint: { 'fill-opacity': 0.35 } },
    { id: 'predios-borde', type: 'line', source: 'predios', paint: { 'line-width': 2 } },
    {
      id: 'predios-lote',
      type: 'symbol',
      source: 'predios',
      minzoom: ZOOM.numeroLote,
      // Lote = caracteres 15-17 de la clave catastral de 22.
      layout: { 'text-field': ['slice', ['coalesce', ['get', 'clave'], ''], 14, 17], 'text-font': fuente, 'text-size': 11 },
      paint: { 'text-halo-width': 1.5 },
    },
    { id: 'seleccion', type: 'line', source: 'predios', filter: ['==', ['get', 'uuid'], ''], paint: { 'line-width': 4 } },
  ],
}

export type Base = 'plano' | 'satelite'

/** Muestra el fondo elegido con los colores del tema. Los mapas sin satelital pasan `plano`. */
export function verFondo(m: maplibregl.Map, base: Base) {
  const ver = (id: string, si: boolean) => m.getLayer(id) && m.setLayoutProperty(id, 'visibility', si ? 'visible' : 'none')
  ver('plano-manzanas', base === 'plano')
  ver('plano-calles', base === 'plano')
  ver('satelite', base === 'satelite')
  const fuente = m.getSource<maplibregl.VectorTileSource>(FUENTE_PREDIOS)
  const teselas = teselasPredios(base)
  if (fuente && fuente.serialize().tiles?.[0] !== teselas) fuente.setTiles([teselas])
  m.setPaintProperty('fondo', 'background-color', colorDeToken('--border'))
  if (m.getLayer('plano-manzanas')) m.setPaintProperty('plano-manzanas', 'fill-color', colorDeToken('--muted'))
  if (m.getLayer('plano-calles')) m.setPaintProperty('plano-calles', 'line-color', colorDeToken('--background'))
}

/**
 * Colores de la cartografía con los tokens de theme.css. Sobre satelital, las líneas y los nombres van en blanco con
 * halo oscuro en los dos temas (#719: con `--background`, en tema oscuro salían verde casi negro sobre la foto).
 */
export function pintarCartografia(m: maplibregl.Map, base: Base) {
  const satelite = base === 'satelite'
  const linea = colorDeToken(satelite ? '--snd-neutro-100' : '--primary')
  const texto = colorDeToken(satelite ? '--snd-neutro-100' : '--foreground')
  const halo = colorDeToken(satelite ? '--snd-neutro-800' : '--background')
  const pintar = (id: string, prop: string, valor: unknown) => m.getLayer(id) && m.setPaintProperty(id, prop, valor)
  pintar('colonias', 'line-color', colorDeToken(satelite ? '--mapa-colonia-satelite' : '--mapa-colonia'))
  for (const id of ['municipio', 'regiones', 'manzanas']) pintar(id, 'line-color', linea)
  // Las manzanas y los lotes pueden compartir borde con la colonia. Mantén visible el trazo discontinuo.
  if (m.getLayer('colonias')) m.moveLayer('colonias')
  for (const id of ['municipio-nombre', 'regiones-nombre', 'colonias-nombre', 'manzanas-numero', 'calles', 'predios-lote', 'lotes-numero']) {
    pintar(id, 'text-color', texto)
    pintar(id, 'text-halo-color', halo)
  }
}
