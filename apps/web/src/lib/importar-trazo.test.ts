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
  test('#654: con un solo trazo el aviso empieza con mayúscula', () => {
    expect(parsearCsv('lon,lat\n-94.45,18.13\n-94.449,18.131\n-94.449,18.13\n-94.45,18.131').errores).toContain('El polígono se cruza consigo mismo.')
    expect(parsearCsv('lon,lat\n-94.45,18.13\n-94.449,18.13').errores).toContain('El trazo tiene menos de 3 vértices distintos.')
  })
  test('#652: tres vértices en línea no encierran un área', () => {
    const r = parsearCsv('lon,lat\n-94.45,18.13\n-94.4495,18.13\n-94.449,18.13')
    expect(r.errores).toContain('Los vértices están casi en línea: el trazo no encierra un área.')
    expect(r.errores.join(' ')).not.toContain('se cruza')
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

describe('cuadro de construcción pegado', () => {
  const utm = [
    [340000, 2005000],
    [340010, 2005000],
    [340010, 2005012],
    [340000, 2005012],
  ]
  const tabla = (filas: (string | number)[][]) => filas.map((f) => f.join('\t')).join('\n')
  test('de Excel, sin encabezado y con número de vértice: UTM', () => {
    const r = parsearCsv(tabla(utm.map(([x, y], i) => [i + 1, x!, y!])))
    expect(r.errores).toEqual([])
    expect(r.avisos.join(' ')).toContain('UTM 15N')
    expect(r.poligonos[0]!.vertices[0]![0]).toBeCloseTo(-94.512344843, 8)
    expect(calcularSuperficieM2(r.poligonos[0]!.vertices)).toBeCloseTo(120, 0)
  })
  test('Y antes que X también se entiende', () => {
    const r = parsearCsv(tabla(utm.map(([x, y]) => [y!, x!])))
    expect(r.errores).toEqual([])
    expect(r.poligonos[0]!.vertices[0]![0]).toBeCloseTo(-94.512344843, 8)
  })
  test('latitud, longitud sin encabezado', () => {
    const r = parsearCsv(CUADRO.split('\n').map((l) => l.split(',').reverse().join(',')).join('\n'))
    expect(r.errores).toEqual([])
    expect(r.poligonos[0]!.vertices[0]).toEqual([-94.45, 18.13])
  })
  test('encabezados en español: este y norte', () => {
    const r = parsearCsv(tabla([['vértice', 'Este', 'Norte'], ...utm.map(([x, y], i) => [i + 1, x!, y!])]))
    expect(r.errores).toEqual([])
    expect(r.poligonos[0]!.vertices).toHaveLength(4)
  })
  test('una columna de más no corre el vértice en silencio', () => {
    const r = parsearCsv('lon,lat\n-94.45,18,13\n-94.449,18.13\n-94.449,18.131\n-94.45,18.131')
    expect(r.errores.join(' ')).toContain('Renglón 2: tiene 3 columnas')
  })
  test('una tabla ancha sin encabezado no se adivina', () => {
    const r = parsearCsv(tabla(utm.map(([x, y], i) => [i + 1, -94.45, 18.13, x!, y!])))
    expect(r.errores.join(' ')).toContain('No se reconocen')
  })
  test('copiado de un PDF: separado por espacios', () => {
    const r = parsearCsv(utm.map(([x, y], i) => `${i + 1}   ${x}  ${y}`).join('\n'))
    expect(r.errores).toEqual([])
    expect(r.poligonos[0]!.vertices).toHaveLength(4)
  })
  test('Excel en español: tabulador y coma decimal', () => {
    const r = parsearCsv(tabla(utm.map(([x, y], i) => [i + 1, `${x},25`, `${y},75`])))
    expect(r.errores).toEqual([])
    const [esperado] = parsearCsv(tabla(utm.map(([x, y], i) => [i + 1, x! + 0.25, y! + 0.75]))).poligonos[0]!.vertices
    expect(r.poligonos[0]!.vertices[0]![0]).toBeCloseTo(esperado![0], 9)
  })
  test('con miles de vértices responde de inmediato', () => {
    const muchos = ['lon,lat', ...Array.from({ length: 15_000 }, (_, i) => `${-94.45 + (i % 100) * 1e-5},${18.13 + Math.floor(i / 100) * 1e-5}`)].join('\n')
    const inicio = performance.now()
    expect(parsearCsv(muchos).errores.join(' ')).toContain('máximo permitido')
    expect(performance.now() - inicio).toBeLessThan(500)
  })
  test('números fuera de rango no se adivinan', () => {
    expect(parsearCsv('1,2\n3,4\n5,6').errores.join(' ')).toContain('No se reconocen')
  })
})

describe('ejemplos descargables', () => {
  const leer = (n: string) => require('node:fs').readFileSync(`public/ejemplos/${n}`, 'utf8') as string
  test.each(['trazo-utm.csv', 'trazo-wgs84.csv'])('%s se importa sin errores', (n) => {
    expect(importarArchivoTrazo({ nombre: n, contenido: leer(n) }).errores).toEqual([])
  })
  test('el CSV en UTM y el de WGS84 son el mismo lote', () => {
    const a = importarArchivoTrazo({ nombre: 'a.csv', contenido: leer('trazo-utm.csv') }).poligonos[0]!.vertices
    const b = importarArchivoTrazo({ nombre: 'b.csv', contenido: leer('trazo-wgs84.csv') }).poligonos[0]!.vertices
    a.forEach((v, i) => {
      expect(v[0]).toBeCloseTo(b[i]![0], 6)
      expect(v[1]).toBeCloseTo(b[i]![1], 6)
    })
  })
  test('el KML se importa sin errores', () => {
    expect(parsearKml(leer('trazo.kml'), { parsearXml: xml }).errores).toEqual([])
  })
})

describe('cuadro con coma de miles', () => {
  test('dice que quite la coma en vez de «encabezado inválido»', () => {
    const r = parsearCsv('344,618.31 2,005,123.45\n344,630.10 2,005,123.45\n344,630.10 2,005,140.00')
    expect(r.poligonos).toEqual([])
    expect(r.errores[0]).toContain('coma de miles')
  })
})
