import type maplibregl from 'maplibre-gl'
import type { StyleSpecification } from 'maplibre-gl'

import { entorno } from '@/lib/entorno'
import { colorDeToken } from '@/lib/tema'

// Centro del levantamiento catastral (db/predios_coatza_poligonos.geojson). Sin predios, el mapa abre aquí.
export const CENTRO: [number, number] = [-94.4706, 18.1447]
export const martin = (capa: string) => new URL(`${entorno.VITE_MARTIN_URL}/${capa}/{z}/{x}/{y}`, location.origin).href.replace(/%7B/g, '{').replace(/%7D/g, '}')

// Fondos de Esri (públicos, sin llave): plano de calles en tema claro, gris oscuro con etiquetas en
// tema oscuro, y satelital. Encima va la cartografía propia (Martin).
const esri = (servicio: string): maplibregl.RasterSourceSpecification => ({
  type: 'raster',
  tileSize: 256,
  tiles: [`https://server.arcgisonline.com/ArcGIS/rest/services/${servicio}/MapServer/tile/{z}/{y}/{x}`],
  attribution: '© Esri, OpenStreetMap y colaboradores',
  maxzoom: 19,
})

const fuente = ['Open Sans Semibold']

/**
 * RF-MAP-02: la cartografía va de lo grande a lo chico según el zoom, para no saturar el mapa:
 * regiones (AGEB) hasta 14 → colonias de 12 a 16 → manzanas desde 14, con su número desde 16 →
 * predios con su número de lote desde 17.
 */
export const ZOOM = { regionesHasta: 14, coloniasDesde: 12, coloniasHasta: 16, manzanasDesde: 14, numeroManzana: 16, numeroLote: 17 }

export const ESTILO: StyleSpecification = {
  version: 8,
  glyphs: 'https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf',
  sources: {
    satelite: esri('World_Imagery'),
    plano: esri('World_Street_Map'),
    'plano-oscuro': esri('Canvas/World_Dark_Gray_Base'),
    'plano-oscuro-etiquetas': esri('Canvas/World_Dark_Gray_Reference'),
    regiones: { type: 'vector', tiles: [martin('regiones')], minzoom: 10, maxzoom: 20 },
    colonias: { type: 'vector', tiles: [martin('colonias')], minzoom: 10, maxzoom: 20 },
    manzanas: { type: 'vector', tiles: [martin('manzanas')], minzoom: 12, maxzoom: 20 },
    calles: { type: 'vector', tiles: [martin('calles')], minzoom: 12, maxzoom: 20 },
    predios: { type: 'geojson', data: { type: 'FeatureCollection', features: [] } },
  },
  layers: [
    { id: 'fondo', type: 'background' },
    { id: 'plano', type: 'raster', source: 'plano' },
    { id: 'plano-oscuro', type: 'raster', source: 'plano-oscuro', layout: { visibility: 'none' } },
    { id: 'plano-oscuro-etiquetas', type: 'raster', source: 'plano-oscuro-etiquetas', layout: { visibility: 'none' } },
    { id: 'satelite', type: 'raster', source: 'satelite', layout: { visibility: 'none' } },
    { id: 'regiones', type: 'line', source: 'regiones', 'source-layer': 'regiones', maxzoom: ZOOM.regionesHasta, paint: { 'line-width': 2 } },
    {
      id: 'regiones-nombre',
      type: 'symbol',
      source: 'regiones',
      'source-layer': 'regiones',
      maxzoom: ZOOM.regionesHasta,
      layout: { 'text-field': ['get', 'nombre'], 'text-font': fuente, 'text-size': 12 },
      paint: { 'text-halo-width': 1.5 },
    },
    {
      id: 'colonias',
      type: 'line',
      source: 'colonias',
      'source-layer': 'colonias',
      minzoom: ZOOM.coloniasDesde,
      maxzoom: ZOOM.coloniasHasta,
      paint: { 'line-width': 1.5, 'line-dasharray': [3, 2] },
    },
    {
      id: 'colonias-nombre',
      type: 'symbol',
      source: 'colonias',
      'source-layer': 'colonias',
      minzoom: ZOOM.coloniasDesde,
      maxzoom: ZOOM.coloniasHasta,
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

/** Muestra el fondo elegido; el plano sigue al tema. Los mapas sin satelital pasan `plano`. */
export function verFondo(m: maplibregl.Map, base: Base, oscuro: boolean) {
  const ver = (id: string, si: boolean) => m.getLayer(id) && m.setLayoutProperty(id, 'visibility', si ? 'visible' : 'none')
  ver('plano', base === 'plano' && !oscuro)
  ver('plano-oscuro', base === 'plano' && oscuro)
  ver('plano-oscuro-etiquetas', base === 'plano' && oscuro)
  ver('satelite', base === 'satelite')
}

/** Colores de la cartografía con los tokens de theme.css. Sobre satelital, las líneas van en claro. */
export function pintarCartografia(m: maplibregl.Map, base: Base) {
  const linea = colorDeToken(base === 'plano' ? '--primary' : '--background')
  const texto = colorDeToken('--foreground')
  const halo = colorDeToken('--background')
  const pintar = (id: string, prop: string, valor: unknown) => m.getLayer(id) && m.setPaintProperty(id, prop, valor)
  for (const id of ['regiones', 'colonias', 'manzanas']) pintar(id, 'line-color', linea)
  for (const id of ['regiones-nombre', 'colonias-nombre', 'manzanas-numero', 'calles', 'predios-lote']) {
    pintar(id, 'text-color', texto)
    pintar(id, 'text-halo-color', halo)
  }
}
