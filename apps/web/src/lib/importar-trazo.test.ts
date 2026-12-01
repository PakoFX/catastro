import { describe, expect, test } from 'bun:test'

import { calcularSuperficieM2, importarArchivoTrazo, parsearCsv, parsearKml, utm15NAWgs84, type DocumentoXml, type ElementoXml } from './importar-trazo'

const CUADRO = '-94.45,18.13\n-94.449,18.13\n-94.449,18.131\n-94.45,18.131'

/** XML mínimo para probar sin DOM: solo etiquetas, sin atributos. */
function xml(texto: string): DocumentoXml {
  const raiz = { tagName: '#raiz', textContent: '', children: [] as ElementoXml[] }
  const pila: { tagName: string; textContent: string; children: ElementoXml[] }[] = [raiz]
  for (const parte of texto.match(/<[^>]+>|[^<]+/g) ?? []) {
    if (parte.startsWith('<?')) continue
    if (parte.startsWith('</')) pila.pop()
    else if (parte.startsWith('<')) {
      const nodo = { tagName: parte.slice(1, -1).split(' ')[0]!, textContent: '', children: [] as ElementoXml[] }
      pila.at(-1)!.children.push(nodo)
      pila.push(nodo)
    } else pila.at(-1)!.textContent += parte
  }
  return { documentElement: raiz.children[0] ?? null }
}

const kml = (poligono: string) => `<kml><Document><Placemark><name>Lote</name><Polygon>${poligono}</Polygon></Placemark></Document></kml>`
const borde = (c: string) => `<outerBoundaryIs><LinearRing><coordinates>${c}</coordinates></LinearRing></outerBoundaryIs>`

describe('coordenadas', () => {
  // Valores de PostGIS: ST_Transform(…, 32615 → 4326) y ST_Area en 32615.
  test('UTM 15N a WGS84 igual que PostGIS', () => {
    const [lon, lat] = utm15NAWgs84(340000, 2005000)
    expect(lon).toBeCloseTo(-94.512344843, 8)
    expect(lat).toBeCloseTo(18.127962211, 8)
  })
  test('superficie igual que PostGIS', () => {
    const area = calcularSuperficieM2([
      [-94.45, 18.13],
      [-94.449, 18.13],
      [-94.449, 18.131],
      [-94.45, 18.131],
    ])
    expect(area).toBeCloseTo(11710.5507, 2)
  })
})

describe('CSV', () => {
  test('lee WGS84, ignora BOM y renglones vacíos, y cierra el anillo', () => {
    const r = parsearCsv(`﻿lon,lat\n\n${CUADRO}\n`)
    expect(r.errores).toEqual([])
    expect(r.poligonos[0]!.vertices).toHaveLength(4)
    expect(r.poligonos[0]!.anilloCerrado).toHaveLength(5)
  })
  test('lee UTM con punto y coma y varios lotes', () => {
    const lote = (n: number, x: number) => [`${n};${x};2005000`, `${n};${x + 10};2005000`, `${n};${x + 10};2005010`].join('\n')
    const r = parsearCsv(`lote;x;y\n${lote(1, 340000)}\n${lote(2, 340020)}`, { minLotes: 2 })
    expect(r.errores).toEqual([])
    expect(r.poligonos.map((p) => Math.round(p.superficieM2))).toEqual([50, 50])
  })
  test.each([
    ['lon,lat\n-94.45,18.13\nxx,18.13\n-94.449,18.131\n-94.45,18.131', 'Renglón 3'],
    ['lon,lat\n-94.45,18.13\n-94.449,18.13', 'menos de 3'],
    ['lon,lat\n-94.45,18.13\n-94.45,18.13\n-94.449,18.13\n-94.449,18.131', 'repetidos'],
    ['lon,lat\n-94.45,18.13\n-94.449,18.131\n-94.449,18.13\n-94.45,18.131', 'se cruza'],
    ['lon,lat\n-99.1,19.4\n-99.1,19.5\n-99.2,19.5', 'fuera del municipio'],
    ['a,b\n1,2', 'Encabezado'],
    ['', 'vacío'],
  ])('avisa el problema: %#', (texto, esperado) => {
    expect(parsearCsv(texto).errores.join(' ')).toContain(esperado)
  })
  test('la cantidad de lotes depende de la orden', () => {
    expect(parsearCsv(`lon,lat\n${CUADRO}`, { minLotes: 2 }).errores.join(' ')).toContain('al menos 2')
  })
})

describe('KML', () => {
  test('lee el polígono y avisa de los huecos', () => {
    const c = CUADRO.split('\n').map((x) => `${x},0`).join(' ')
    const r = parsearKml(kml(`${borde(`${c} -94.45,18.13,0`)}<innerBoundaryIs></innerBoundaryIs>`), { parsearXml: xml, lotesEsperados: 1 })
    expect(r.errores).toEqual([])
    expect(r.avisos.join(' ')).toContain('huecos')
    expect(r.poligonos[0]!.vertices).toHaveLength(4)
  })
  test('rechaza entidades y archivos enormes', () => {
    expect(parsearKml('<!DOCTYPE x [<!ENTITY a "b">]><kml/>', { parsearXml: xml }).errores.join(' ')).toContain('seguridad')
    expect(importarArchivoTrazo({ nombre: 'a.kml', contenido: '', bytes: 2 * 1024 * 1024 }).errores.join(' ')).toContain('1 MB')
  })
  test('solo acepta .kml y .csv', () => {
    expect(importarArchivoTrazo({ nombre: 'a.shp', contenido: 'x' }).errores.join(' ')).toContain('.kml')
  })
})
