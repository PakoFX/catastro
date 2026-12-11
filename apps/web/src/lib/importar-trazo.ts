import { z } from 'zod'

import type { Vertice } from '@/lib/ordenes'

/** #652: menos de 1 m² es un trazo degenerado (vértices en línea), no un predio. */
const AREA_MINIMA_M2 = 1
export const MAX_BYTES_ARCHIVO = 1024 * 1024 // 1 MB
export const MAX_VERTICES_TOTALES = 500

export const LIMITE_MUNICIPIO = {
  lonMin: -94.75,
  lonMax: -94.15,
  latMin: 17.95,
  latMax: 18.25,
} as const

const EPSILON_COORD = 1e-9
const EPSILON_CRUCE = 1e-15

// Parámetros del elipsoide WGS84 y proyección UTM zona 15N (EPSG:32615).
const WGS84_A = 6378137.0
const WGS84_F = 1 / 298.257223563
const WGS84_E2 = 2 * WGS84_F - WGS84_F * WGS84_F
const WGS84_E4 = WGS84_E2 * WGS84_E2
const WGS84_E6 = WGS84_E4 * WGS84_E2
const WGS84_EP2 = WGS84_E2 / (1 - WGS84_E2)
const UTM15N_MERIDIANO_RAD = (-93 * Math.PI) / 180
const UTM15N_K0 = 0.9996
const UTM15N_FALSO_ESTE = 500000
const UTM15N_FALSO_NORTE = 0
const RAD_A_GRADOS = 180 / Math.PI
const GRADOS_A_RAD = Math.PI / 180

const esquemaNumero = z.number().finite()
const esquemaParCoordenadas = z.tuple([esquemaNumero, esquemaNumero])
const esquemaExtension = z.enum(['kml', 'csv'])

export const esquemaEntradaArchivo = z.object({
  nombre: z.string().trim().min(1, 'El archivo no tiene nombre.'),
  contenido: z.string(),
  bytes: z.number().int().nonnegative().optional(),
})

export const esquemaPoligonoImportado = z.object({
  nombre: z.string().min(1),
  vertices: z.array(esquemaParCoordenadas),
  anilloCerrado: z.array(esquemaParCoordenadas),
  cerradoAutomaticamente: z.boolean(),
  superficieM2: z.number().finite().nonnegative(),
})

export type EntradaArchivo = z.input<typeof esquemaEntradaArchivo>
export type PoligonoImportado = z.infer<typeof esquemaPoligonoImportado>

export interface ElementoXml {
  readonly localName?: string
  readonly tagName: string
  readonly textContent: string | null
  readonly children: ArrayLike<ElementoXml>
}

export interface DocumentoXml {
  readonly documentElement: ElementoXml | null
}

export type ParseadorXml = (xml: string) => DocumentoXml

export interface OpcionesImportacion {
  /** Cantidad exacta de polígonos que exige la orden (p. ej. 1 en alta o fusión). */
  lotesEsperados?: number
  /** Mínimo de lotes cuando la orden no fija una cantidad exacta (p. ej. 2 en subdivisión). */
  minLotes?: number
  /** Máximo de lotes permitidos (p. ej. 50 en subdivisión). */
  maxLotes?: number
  /** Tamaño del archivo en bytes; si se omite se calcula desde el contenido UTF-8. */
  bytes?: number
  /** Parseador XML alternativo para pruebas sin DOM del navegador. */
  parsearXml?: ParseadorXml
}

export interface ResultadoImportacion {
  formato: 'kml' | 'csv' | null
  poligonos: PoligonoImportado[]
  errores: string[]
  avisos: string[]
  totalVertices: number
}

interface PoligonoCrudo {
  nombre: string
  vertices: Vertice[]
}

/** Usa el DOMParser del navegador para leer KML (XML). Separada para probar la lógica sin DOM. */
export function parsearXmlNavegador(xml: string): DocumentoXml {
  if (typeof DOMParser === 'undefined') {
    throw new Error('El entorno no dispone de DOMParser para leer KML.')
  }
  return new DOMParser().parseFromString(xml, 'application/xml')
}

/**
 * Convierte coordenadas UTM zona 15N (EPSG:32615) a WGS84 [lon, lat] en grados
 * mediante la fórmula inversa de Transversal de Mercator (Snyder, USGS 1395).
 */
export function utm15NAWgs84(x: number, y: number): Vertice {
  const dx = x - UTM15N_FALSO_ESTE
  const dy = y - UTM15N_FALSO_NORTE

  const m = dy / UTM15N_K0
  const mu = m / (WGS84_A * (1 - WGS84_E2 / 4 - (3 * WGS84_E4) / 64 - (5 * WGS84_E6) / 256))

  const raiz = Math.sqrt(1 - WGS84_E2)
  const e1 = (1 - raiz) / (1 + raiz)
  const e1_2 = e1 * e1
  const e1_3 = e1_2 * e1
  const e1_4 = e1_2 * e1_2

  const phi1 =
    mu +
    ((3 * e1) / 2 - (27 * e1_3) / 32) * Math.sin(2 * mu) +
    ((21 * e1_2) / 16 - (55 * e1_4) / 32) * Math.sin(4 * mu) +
    ((151 * e1_3) / 96) * Math.sin(6 * mu) +
    ((1097 * e1_4) / 512) * Math.sin(8 * mu)

  const sinPhi1 = Math.sin(phi1)
  const cosPhi1 = Math.cos(phi1)
  const tanPhi1 = Math.tan(phi1)

  const c1 = WGS84_EP2 * cosPhi1 * cosPhi1
  const t1 = tanPhi1 * tanPhi1
  const denom = 1 - WGS84_E2 * sinPhi1 * sinPhi1
  const n1 = WGS84_A / Math.sqrt(denom)
  const r1 = (WGS84_A * (1 - WGS84_E2)) / Math.pow(denom, 1.5)
  const d = dx / (n1 * UTM15N_K0)

  const d2 = d * d
  const d3 = d2 * d
  const d4 = d2 * d2
  const d5 = d4 * d
  const d6 = d4 * d2

  const latRad =
    phi1 -
    ((n1 * tanPhi1) / r1) *
      (d2 / 2 -
        ((5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * WGS84_EP2) * d4) / 24 +
        ((61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * WGS84_EP2 - 3 * c1 * c1) * d6) / 720)

  const lonRad =
    UTM15N_MERIDIANO_RAD +
    (d -
      ((1 + 2 * t1 + c1) * d3) / 6 +
      ((5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * WGS84_EP2 + 24 * t1 * t1) * d5) / 120) /
      cosPhi1

  return [lonRad * RAD_A_GRADOS, latRad * RAD_A_GRADOS]
}

/** Proyecta WGS84 [lon, lat] a UTM zona 15N (EPSG:32615) en metros para cálculo de superficie. */
export function wgs84AUtm15N(lon: number, lat: number): [number, number] {
  const phi = lat * GRADOS_A_RAD
  const lam = lon * GRADOS_A_RAD
  const sinPhi = Math.sin(phi)
  const cosPhi = Math.cos(phi)
  const tanPhi = Math.tan(phi)

  const n = WGS84_A / Math.sqrt(1 - WGS84_E2 * sinPhi * sinPhi)
  const t = tanPhi * tanPhi
  const c = WGS84_EP2 * cosPhi * cosPhi
  const a = (lam - UTM15N_MERIDIANO_RAD) * cosPhi
  const a2 = a * a
  const a3 = a2 * a
  const a4 = a2 * a2
  const a5 = a4 * a
  const a6 = a4 * a2

  const m =
    WGS84_A *
    ((1 - WGS84_E2 / 4 - (3 * WGS84_E4) / 64 - (5 * WGS84_E6) / 256) * phi -
      ((3 * WGS84_E2) / 8 + (3 * WGS84_E4) / 32 + (45 * WGS84_E6) / 1024) * Math.sin(2 * phi) +
      ((15 * WGS84_E4) / 256 + (45 * WGS84_E6) / 1024) * Math.sin(4 * phi) -
      ((35 * WGS84_E6) / 3072) * Math.sin(6 * phi))

  const x =
    UTM15N_FALSO_ESTE +
    UTM15N_K0 *
      n *
      (a + ((1 - t + c) * a3) / 6 + ((5 - 18 * t + t * t + 72 * c - 58 * WGS84_EP2) * a5) / 120)

  const y =
    UTM15N_FALSO_NORTE +
    UTM15N_K0 *
      (m +
        n *
          tanPhi *
          (a2 / 2 +
            ((5 - t + 9 * c + 4 * c * c) * a4) / 24 +
            ((61 - 58 * t + t * t + 600 * c - 330 * WGS84_EP2) * a6) / 720))

  return [x, y]
}

/** Superficie aproximada en m² proyectando cada vértice a UTM 15N y aplicando fórmula de Gauss (shoelace). */
export function calcularSuperficieM2(vertices: readonly Vertice[]): number {
  if (vertices.length < 3) return 0
  const proyectados = vertices.map(([lon, lat]) => wgs84AUtm15N(lon, lat))
  const origen = proyectados[0]
  if (!origen) return 0
  let suma = 0
  for (let i = 0; i < proyectados.length; i++) {
    const actual = proyectados[i]
    const siguiente = proyectados[(i + 1) % proyectados.length]
    if (!actual || !siguiente) continue
    const x1 = actual[0] - origen[0]
    const y1 = actual[1] - origen[1]
    const x2 = siguiente[0] - origen[0]
    const y2 = siguiente[1] - origen[1]
    suma += x1 * y2 - x2 * y1
  }
  return Math.abs(suma) / 2
}

export function verticesIguales(a: Vertice, b: Vertice): boolean {
  return Math.abs(a[0] - b[0]) <= EPSILON_COORD && Math.abs(a[1] - b[1]) <= EPSILON_COORD
}

export function estaDentroMunicipio(v: Vertice): boolean {
  return (
    v[0] >= LIMITE_MUNICIPIO.lonMin &&
    v[0] <= LIMITE_MUNICIPIO.lonMax &&
    v[1] >= LIMITE_MUNICIPIO.latMin &&
    v[1] <= LIMITE_MUNICIPIO.latMax
  )
}

/**
 * Normaliza el anillo: separa los vértices abiertos (para el editor y la API) y garantiza
 * `anilloCerrado` con el primer vértice al final.
 */
export function cerrarAnillo(crudos: readonly Vertice[]): {
  vertices: Vertice[]
  anilloCerrado: Vertice[]
  cerradoAutomaticamente: boolean
} {
  const primero = crudos[0]
  const ultimo = crudos[crudos.length - 1]
  const yaCerrado = crudos.length >= 2 && !!primero && !!ultimo && verticesIguales(primero, ultimo)
  const vertices = yaCerrado ? crudos.slice(0, -1) : [...crudos]
  const inicio = vertices[0]
  const anilloCerrado = vertices.length >= 3 && inicio ? [...vertices, inicio] : [...vertices]
  return {
    vertices,
    anilloCerrado,
    cerradoAutomaticamente: !yaCerrado && vertices.length >= 3,
  }
}

export function contarVerticesDistintos(vertices: readonly Vertice[]): number {
  const unicos: Vertice[] = []
  for (const v of vertices) {
    if (!unicos.some((u) => verticesIguales(u, v))) unicos.push(v)
  }
  return unicos.length
}

/** Devuelve el índice 0-based del primer par consecutivo repetido, o -1 si no hay. */
export function indiceVerticeRepetidoSeguido(crudos: readonly Vertice[]): number {
  for (let i = 0; i < crudos.length - 1; i++) {
    const a = crudos[i]
    const b = crudos[i + 1]
    if (a && b && verticesIguales(a, b)) return i
  }
  return -1
}

function orientacion(p: Vertice, q: Vertice, r: Vertice): number {
  return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])
}

function puntoEnSegmento(p: Vertice, a: Vertice, b: Vertice): boolean {
  return (
    p[0] >= Math.min(a[0], b[0]) - EPSILON_COORD &&
    p[0] <= Math.max(a[0], b[0]) + EPSILON_COORD &&
    p[1] >= Math.min(a[1], b[1]) - EPSILON_COORD &&
    p[1] <= Math.max(a[1], b[1]) + EPSILON_COORD
  )
}

function segmentosSeCruzan(a: Vertice, b: Vertice, c: Vertice, d: Vertice): boolean {
  const o1 = orientacion(a, b, c)
  const o2 = orientacion(a, b, d)
  const o3 = orientacion(c, d, a)
  const o4 = orientacion(c, d, b)

  if (
    ((o1 > EPSILON_CRUCE && o2 < -EPSILON_CRUCE) || (o1 < -EPSILON_CRUCE && o2 > EPSILON_CRUCE)) &&
    ((o3 > EPSILON_CRUCE && o4 < -EPSILON_CRUCE) || (o3 < -EPSILON_CRUCE && o4 > EPSILON_CRUCE))
  ) {
    return true
  }

  if (Math.abs(o1) <= EPSILON_CRUCE && puntoEnSegmento(c, a, b)) return true
  if (Math.abs(o2) <= EPSILON_CRUCE && puntoEnSegmento(d, a, b)) return true
  if (Math.abs(o3) <= EPSILON_CRUCE && puntoEnSegmento(a, c, d)) return true
  if (Math.abs(o4) <= EPSILON_CRUCE && puntoEnSegmento(b, c, d)) return true
  return false
}

/** Detecta autointersección entre aristas no adyacentes de un anillo abierto. */
export function tieneAutointerseccion(vertices: readonly Vertice[]): boolean {
  const n = vertices.length
  if (n < 4) return false
  for (let i = 0; i < n; i++) {
    const a = vertices[i]
    const b = vertices[(i + 1) % n]
    if (!a || !b) continue
    for (let j = i + 2; j < n; j++) {
      if (i === 0 && j === n - 1) continue
      const c = vertices[j]
      const d = vertices[(j + 1) % n]
      if (!c || !d) continue
      if (segmentosSeCruzan(a, b, c, d)) return true
    }
  }
  return false
}

function bytesUtf8(texto: string): number {
  return new TextEncoder().encode(texto).byteLength
}

function quitarBom(texto: string): string {
  return texto.replace(/^\uFEFF/, '')
}

function limpiarCelda(celda: string): string {
  return celda.trim().replace(/^["'](.*)["']$/, '$1').trim()
}

function parsearNumeroEstricto(texto: string | undefined): number | null {
  if (texto === undefined) return null
  const limpio = limpiarCelda(texto)
  if (limpio === '') return null
  const n = Number(limpio)
  const validado = esquemaNumero.safeParse(n)
  return validado.success ? validado.data : null
}

function validarPoligonos(
  formato: 'kml' | 'csv',
  crudos: PoligonoCrudo[],
  erroresPrevios: string[],
  avisos: string[],
  opciones: OpcionesImportacion,
): ResultadoImportacion {
  const errores = [...erroresPrevios]
  const validados: { poligono: PoligonoImportado; originales: Vertice[] }[] = []

  for (const crudo of crudos) {
    const { vertices, anilloCerrado, cerradoAutomaticamente } = cerrarAnillo(crudo.vertices)
    const superficieM2 = calcularSuperficieM2(vertices)
    const validado = esquemaPoligonoImportado.safeParse({
      nombre: crudo.nombre,
      vertices,
      anilloCerrado,
      cerradoAutomaticamente,
      superficieM2,
    })
    if (!validado.success) {
      errores.push(`${crudo.nombre}: los datos del polígono no son válidos.`)
      continue
    }
    validados.push({ poligono: validado.data, originales: crudo.vertices })
  }

  const poligonos = validados.map((item) => item.poligono)
  const totalVertices = poligonos.reduce((suma, p) => suma + p.vertices.length, 0)
  if (totalVertices > MAX_VERTICES_TOTALES) {
    // Se corta aquí: buscar cruces es cuadrático y con miles de vértices congela la pantalla.
    errores.push(`El archivo tiene ${totalVertices} vértices; el máximo permitido es ${MAX_VERTICES_TOTALES}.`)
    return { formato, poligonos, errores, avisos, totalVertices }
  }

  const varios = validados.length > 1
  for (const { poligono: pol, originales } of validados) {
    // #654: con un solo trazo el mensaje empieza con mayúscula; con varios, después del nombre del lote.
    const decir = (texto: string) => (varios ? `${pol.nombre}: ${texto}` : texto.charAt(0).toUpperCase() + texto.slice(1))

    const repetido = indiceVerticeRepetidoSeguido(originales)
    if (repetido >= 0) {
      errores.push(decir(`hay vértices repetidos seguidos (vértices ${repetido + 1} y ${repetido + 2}).`))
    }

    const distintos = contarVerticesDistintos(pol.vertices)
    if (distintos < 3) {
      errores.push(decir('el trazo tiene menos de 3 vértices distintos.'))
    }

    if (pol.vertices.some((v) => !estaDentroMunicipio(v))) {
      errores.push(decir('el trazo tiene vértices fuera del municipio de Coatzacoalcos.'))
    }

    // #652: tres vértices casi en línea no se cruzan, pero tampoco encierran nada (el servidor lo rechaza como cruce).
    if (repetido < 0 && distintos >= 3 && tieneAutointerseccion(pol.vertices)) {
      errores.push(decir('el polígono se cruza consigo mismo.'))
    } else if (repetido < 0 && distintos >= 3 && pol.superficieM2 < AREA_MINIMA_M2) {
      errores.push(decir('los vértices están casi en línea: el trazo no encierra un área.'))
    }
  }

  if (poligonos.length > 0) {
    if (opciones.lotesEsperados !== undefined && poligonos.length !== opciones.lotesEsperados) {
      const etiqueta = opciones.lotesEsperados === 1 ? '1 polígono' : `${opciones.lotesEsperados} lotes`
      errores.push(`La orden requiere ${etiqueta} y el archivo trae ${poligonos.length}.`)
    } else {
      if (opciones.minLotes !== undefined && poligonos.length < opciones.minLotes) {
        errores.push(`La orden requiere al menos ${opciones.minLotes} lotes y el archivo trae ${poligonos.length}.`)
      }
      if (opciones.maxLotes !== undefined && poligonos.length > opciones.maxLotes) {
        errores.push(`La orden permite máximo ${opciones.maxLotes} lotes y el archivo trae ${poligonos.length}.`)
      }
    }
  }

  return { formato, poligonos, errores, avisos, totalVertices }
}

/** Parsea y valida un CSV de vértices (`lon,lat` en WGS84 o `x,y` en UTM 15N, con columna opcional `lote`). */
export function parsearCsv(contenido: string, opciones: OpcionesImportacion = {}): ResultadoImportacion {
  const bytes = opciones.bytes ?? bytesUtf8(contenido)
  if (bytes > MAX_BYTES_ARCHIVO) {
    return {
      formato: 'csv',
      poligonos: [],
      errores: ['El archivo supera el límite de 1 MB.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const lineas = quitarBom(contenido).split(/\r\n|\n|\r/)
  const noVacias: { renglon: number; texto: string }[] = []
  for (let i = 0; i < lineas.length; i++) {
    const texto = lineas[i] ?? ''
    if (texto.trim() !== '') noVacias.push({ renglon: i + 1, texto })
  }

  const encabezadoLinea = noVacias[0]
  if (!encabezadoLinea) {
    return {
      formato: 'csv',
      poligonos: [],
      errores: ['El archivo CSV está vacío.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  // Excel pega con tabulador y un PDF con espacios; los CSV usan «,» o «;». El tabulador y el «;»
  // mandan sobre la coma, que entonces puede ser decimal (Excel en español); sin ninguno, espacios.
  const primera = encabezadoLinea.texto
  const separador: string | RegExp = primera.includes('\t') ? '\t' : primera.includes(';') ? ';' : primera.includes(',') ? ',' : /\s+/
  const comaDecimal = separador !== ','
  const partir = (texto: string) =>
    texto
      .trim()
      .split(separador)
      .map((c) => (comaDecimal ? c.replace(/^(\s*-?\d+),(\d+\s*)$/, '$1.$2') : c))

  const columnas = partir(primera).map((c) => limpiarCelda(c).toLowerCase())
  const idxLon = columnas.findIndex((c) => ['lon', 'lng', 'long', 'longitud'].includes(c))
  const idxLat = columnas.findIndex((c) => ['lat', 'latitud'].includes(c))
  const idxX = columnas.findIndex((c) => ['x', 'este', 'e'].includes(c))
  const idxY = columnas.findIndex((c) => ['y', 'norte', 'n'].includes(c))
  const idxLote = columnas.findIndex((c) => c === 'lote')
  const avisos: string[] = []

  let sistema: 'wgs84' | 'utm15n'
  let idxA: number
  let idxB: number
  let desde = 1
  const sinEncabezado = columnas.length >= 2 && columnas.every((c) => c === '' || parsearNumeroEstricto(c) !== null)
  if (idxLon >= 0 && idxLat >= 0) {
    sistema = 'wgs84'
    idxA = idxLon
    idxB = idxLat
  } else if (idxX >= 0 && idxY >= 0) {
    sistema = 'utm15n'
    idxA = idxX
    idxB = idxY
  } else if (sinEncabezado) {
    // Cuadro de construcción pegado sin encabezado: las dos últimas columnas son las coordenadas
    // (la primera suele ser el número de vértice). El sistema y el orden se deducen por magnitud.
    const inferido = inferirColumnas(columnas.map((c) => parsearNumeroEstricto(c)))
    if (!inferido) {
      return {
        formato: 'csv',
        poligonos: [],
        errores: ['No se reconocen las coordenadas. Pega dos columnas (X y Y en UTM 15N, o latitud y longitud), con el número de vértice primero si quieres, o pon encabezado: x,y o lon,lat.'],
        avisos: [],
        totalVertices: 0,
      }
    }
    ;({ sistema, idxA, idxB } = inferido)
    desde = 0
    avisos.push(inferido.aviso)
  } else {
    return {
      formato: 'csv',
      poligonos: [],
      // «344,618.31»: la coma de miles parte el número en dos columnas y el renglón parecía un encabezado.
      errores: [
        /\d,\d{3}\.\d/.test(primera)
          ? 'Los números traen coma de miles (344,618.31). Quítala (344618.31) o copia el cuadro desde Excel, que pega con tabuladores.'
          : 'Encabezado inválido: usa columnas lon,lat (WGS84) o x,y (UTM 15N).',
      ],
      avisos: [],
      totalVertices: 0,
    }
  }

  if (noVacias.length < 1 + desde) {
    return {
      formato: 'csv',
      poligonos: [],
      errores: ['El archivo CSV no contiene vértices.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const errores: string[] = []
  const grupos = new Map<string, Vertice[]>()

  for (let i = desde; i < noVacias.length; i++) {
    const fila = noVacias[i]
    if (!fila) continue
    const celdas = partir(fila.texto)
    // Una celda de más o de menos (p. ej. «-94.45,18,13») correría las columnas sin avisar.
    if (celdas.length !== columnas.length) {
      errores.push(`Renglón ${fila.renglon}: tiene ${celdas.length} columnas y el primer renglón ${columnas.length}.`)
      continue
    }

    let claveLote = 'Lote 1'
    if (idxLote >= 0) {
      const valorLote = limpiarCelda(celdas[idxLote] ?? '')
      if (!valorLote) {
        errores.push(`Renglón ${fila.renglon}: falta el valor de lote.`)
        continue
      }
      claveLote = `Lote ${valorLote}`
    }

    const nA = parsearNumeroEstricto(celdas[idxA])
    const nB = parsearNumeroEstricto(celdas[idxB])
    const par = esquemaParCoordenadas.safeParse([nA, nB])
    if (!par.success) {
      errores.push(`Renglón ${fila.renglon}: coordenadas no numéricas.`)
      continue
    }

    const vertice: Vertice = sistema === 'utm15n' ? utm15NAWgs84(par.data[0], par.data[1]) : [par.data[0], par.data[1]]
    const lista = grupos.get(claveLote)
    if (lista) lista.push(vertice)
    else grupos.set(claveLote, [vertice])
  }

  const crudos: PoligonoCrudo[] = Array.from(grupos.entries()).map(([nombre, vertices]) => ({
    nombre,
    vertices,
  }))

  return validarPoligonos('csv', crudos, errores, avisos, opciones)
}

/**
 * Sin encabezado: toma las dos últimas columnas numéricas. Valores en metros (cientos de miles y
 * millones) son UTM 15N; en grados, la longitud de Coatzacoalcos es negativa y la latitud ~18, así
 * que también se acepta el orden lat,lon que traen muchos planos.
 */
function inferirColumnas(numeros: (number | null)[]): { sistema: 'wgs84' | 'utm15n'; idxA: number; idxB: number; aviso: string } | null {
  // Solo dos columnas, o tres con el número de vértice primero; una tabla más ancha necesita encabezado.
  const conNumero = numeros.length === 3 && Number.isInteger(numeros[0])
  if (numeros.length !== 2 && !conNumero) return null
  const [i, j] = conNumero ? [1, 2] : [0, 1]
  const a = numeros[i]
  const b = numeros[j]
  if (a === null || a === undefined || b === null || b === undefined) return null
  const esX = (n: number) => n > 100_000 && n < 1_000_000
  const esY = (n: number) => n > 1_000_000 && n < 10_000_000
  const zona = ' Se supone la zona 15N, la de Coatzacoalcos; un plano en otra zona queda fuera del municipio.'
  if (esX(a) && esY(b)) return { sistema: 'utm15n', idxA: i, idxB: j, aviso: `Sin encabezado: se leyó como X, Y en UTM 15N (metros).${zona}` }
  if (esY(a) && esX(b)) return { sistema: 'utm15n', idxA: j, idxB: i, aviso: `Sin encabezado: se leyó como Y, X en UTM 15N (metros).${zona}` }
  if (a < 0 && b > 0 && b <= 90) return { sistema: 'wgs84', idxA: i, idxB: j, aviso: 'Sin encabezado: se leyó como longitud, latitud (WGS84).' }
  if (a > 0 && a <= 90 && b < 0) return { sistema: 'wgs84', idxA: j, idxB: i, aviso: 'Sin encabezado: se leyó como latitud, longitud (WGS84).' }
  return null
}

function nombreLocal(el: ElementoXml): string {
  if (el.localName) return el.localName
  const partes = el.tagName.split(':')
  return partes[partes.length - 1] ?? el.tagName
}

function hijosDe(el: ElementoXml): ElementoXml[] {
  const lista: ElementoXml[] = []
  for (let i = 0; i < el.children.length; i++) {
    const hijo = el.children[i]
    if (hijo) lista.push(hijo)
  }
  return lista
}

function buscarDescendientes(raiz: ElementoXml, nombre: string): ElementoXml[] {
  const objetivo = nombre.toLowerCase()
  const encontrados: ElementoXml[] = []
  const pila: ElementoXml[] = [raiz]
  while (pila.length > 0) {
    const actual = pila.pop()
    if (!actual) continue
    if (nombreLocal(actual).toLowerCase() === objetivo) encontrados.push(actual)
    const hijos = hijosDe(actual)
    for (let i = hijos.length - 1; i >= 0; i--) {
      const h = hijos[i]
      if (h) pila.push(h)
    }
  }
  return encontrados
}

function poligonosDePlacemark(placemark: ElementoXml): ElementoXml[] {
  const poligonos: ElementoXml[] = []
  for (const hijo of hijosDe(placemark)) {
    const etiqueta = nombreLocal(hijo).toLowerCase()
    if (etiqueta === 'polygon') {
      poligonos.push(hijo)
    } else if (etiqueta === 'multigeometry') {
      poligonos.push(...buscarDescendientes(hijo, 'Polygon'))
    }
  }
  return poligonos
}

/** Parsea y valida un archivo KML leyendo `Placemark` con `Polygon` o `MultiGeometry` con `Polygon`. */
export function parsearKml(contenido: string, opciones: OpcionesImportacion = {}): ResultadoImportacion {
  const bytes = opciones.bytes ?? bytesUtf8(contenido)
  if (bytes > MAX_BYTES_ARCHIVO) {
    return {
      formato: 'kml',
      poligonos: [],
      errores: ['El archivo supera el límite de 1 MB.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const limpio = quitarBom(contenido)
  if (/<!\s*(DOCTYPE|ENTITY)\b/i.test(limpio)) {
    return {
      formato: 'kml',
      poligonos: [],
      errores: ['Archivo KML rechazado por seguridad: no se permite DOCTYPE ni ENTITY.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  let doc: DocumentoXml
  try {
    doc = (opciones.parsearXml ?? parsearXmlNavegador)(limpio)
  } catch {
    return {
      formato: 'kml',
      poligonos: [],
      errores: ['No se pudo leer el archivo KML.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  if (!doc.documentElement || buscarDescendientes(doc.documentElement, 'parsererror').length > 0) {
    return {
      formato: 'kml',
      poligonos: [],
      errores: ['El archivo KML no tiene un XML válido.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const placemarks = buscarDescendientes(doc.documentElement, 'Placemark')
  const errores: string[] = []
  const avisos: string[] = []
  const crudos: PoligonoCrudo[] = []

  for (let pIdx = 0; pIdx < placemarks.length; pIdx++) {
    const pm = placemarks[pIdx]
    if (!pm) continue
    const poligonosXml = poligonosDePlacemark(pm)
    if (poligonosXml.length === 0) continue

    const nodoNombre = hijosDe(pm).find((h) => nombreLocal(h).toLowerCase() === 'name')
    const nombreBase = nodoNombre?.textContent?.trim() || `Placemark ${pIdx + 1}`

    for (let gIdx = 0; gIdx < poligonosXml.length; gIdx++) {
      const polXml = poligonosXml[gIdx]
      if (!polXml) continue
      const etiqueta = poligonosXml.length > 1 ? `${nombreBase} (${gIdx + 1})` : nombreBase

      if (buscarDescendientes(polXml, 'innerBoundaryIs').length > 0) {
        avisos.push(`${etiqueta}: no se aceptan huecos (innerBoundaryIs); se omitieron.`)
      }

      const outer = hijosDe(polXml).find((h) => nombreLocal(h).toLowerCase() === 'outerboundaryis')
      const ring = outer ? buscarDescendientes(outer, 'LinearRing')[0] : undefined
      const coordsNodo = ring ? buscarDescendientes(ring, 'coordinates')[0] : undefined
      const textoCoords = coordsNodo?.textContent?.trim() ?? ''

      if (!textoCoords) {
        errores.push(`${etiqueta}: no tiene coordenadas en outerBoundaryIs.`)
        continue
      }

      const tokens = textoCoords.split(/\s+/).filter(Boolean)
      const vertices: Vertice[] = []
      let tuvoErrorCoord = false

      for (let vIdx = 0; vIdx < tokens.length; vIdx++) {
        const token = tokens[vIdx]
        if (!token) continue
        const partes = token.split(',')
        if (partes.length < 2 || partes.length > 3) {
          errores.push(`${etiqueta}: coordenada no numérica en el vértice ${vIdx + 1}.`)
          tuvoErrorCoord = true
          continue
        }
        const lon = parsearNumeroEstricto(partes[0])
        const lat = parsearNumeroEstricto(partes[1])
        const altValida = partes[2] === undefined || partes[2].trim() === '' || parsearNumeroEstricto(partes[2]) !== null
        const par = esquemaParCoordenadas.safeParse([lon, lat])
        if (!par.success || !altValida) {
          errores.push(`${etiqueta}: coordenada no numérica en el vértice ${vIdx + 1}.`)
          tuvoErrorCoord = true
          continue
        }
        vertices.push([par.data[0], par.data[1]])
      }

      if (vertices.length > 0 || !tuvoErrorCoord) {
        crudos.push({ nombre: etiqueta, vertices })
      }
    }
  }

  if (crudos.length === 0 && errores.length === 0) {
    return {
      formato: 'kml',
      poligonos: [],
      errores: ['El archivo KML no contiene polígonos.'],
      avisos,
      totalVertices: 0,
    }
  }

  return validarPoligonos('kml', crudos, errores, avisos, opciones)
}

/** Valida en frontera con Zod el archivo recibido y lo importa como KML o CSV. */
export function importarArchivoTrazo(entrada: unknown, opciones: OpcionesImportacion = {}): ResultadoImportacion {
  const validado = esquemaEntradaArchivo.safeParse(entrada)
  if (!validado.success) {
    return {
      formato: null,
      poligonos: [],
      errores: [validado.error.issues[0]?.message ?? 'El archivo recibido no es válido.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const { nombre, contenido, bytes } = validado.data
  const extCruda = nombre.includes('.') ? nombre.split('.').pop()?.toLowerCase() : undefined
  const ext = esquemaExtension.safeParse(extCruda)
  if (!ext.success) {
    return {
      formato: null,
      poligonos: [],
      errores: ['Formato no compatible: elige un archivo .kml o .csv.'],
      avisos: [],
      totalVertices: 0,
    }
  }

  const opts: OpcionesImportacion = { ...opciones, bytes: bytes ?? opciones.bytes }
  return ext.data === 'kml' ? parsearKml(contenido, opts) : parsearCsv(contenido, opts)
}
