/**
 * DIO-8 · RF-DOC-03: la CURP y el nombre del frente de la INE, sacados del texto que leyó el OCR. No vienen en ningún
 * QR: el pequeño solo trae el CIC y el identificador del ciudadano, y los otros dos van cifrados para la app del INE.
 * El OCR se equivoca, así que esto solo propone: el Gestor compara con la credencial y corrige.
 */

/** Dónde suele confundir letras con números el OCR, según lo que toca en cada posición de la CURP. */
const A_LETRA: Record<string, string> = { '0': 'O', '1': 'I', '2': 'Z', '4': 'A', '5': 'S', '6': 'G', '8': 'B' }
const A_NUMERO: Record<string, string> = { O: '0', Q: '0', D: '0', I: '1', L: '1', Z: '2', A: '4', S: '5', G: '6', T: '7', B: '8' }

// 4 letras, fecha AAMMDD, sexo (H, M o X), 2 letras de entidad, 3 consonantes, diferenciador y dígito verificador.
const CURP = /^[A-Z]{4}\d{6}[HMX][A-Z]{5}[A-Z\d]\d$/
const LETRAS = new Set([0, 1, 2, 3, 10, 11, 12, 13, 14, 15])
const NUMEROS = new Set([4, 5, 6, 7, 8, 9, 17])
const DICCIONARIO = '0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ'

/** El mismo cálculo que `Curp` en `Catastro.Core`: con él se descartan las lecturas que solo se parecen a una CURP. */
function digitoVerificador(primeros17: string): number {
  let suma = 0
  for (let i = 0; i < 17; i++) suma += Math.max(DICCIONARIO.indexOf(primeros17[i] ?? ''), 0) * (18 - i)
  return (10 - (suma % 10)) % 10
}

/**
 * Letras o números según la posición. El diferenciador (17.º) es dígito si nació en el siglo XX y letra si en el XXI;
 * el verificador no distingue O de 0 ahí (pesa 2). Quien tiene INE ya cumplió 18: si el año no puede ser del XXI, va
 * dígito; si puede, se respeta lo que leyó el OCR.
 */
function corregirCurp(candidata: string): string | null {
  const base = [...candidata].map((ch, i) => (LETRAS.has(i) ? (A_LETRA[ch] ?? ch) : NUMEROS.has(i) ? (A_NUMERO[ch] ?? ch) : ch))
  const dif = base[16] ?? ''
  const siglo20 = Number(base.slice(4, 6).join('')) > (new Date().getFullYear() - 18) % 100
  const opciones = siglo20 ? [A_NUMERO[dif] ?? dif, dif] : [dif, A_LETRA[dif] ?? dif, A_NUMERO[dif] ?? dif]
  for (const d of new Set(opciones)) {
    const c = [...base.slice(0, 16), d, ...base.slice(17)].join('')
    if (CURP.test(c) && digitoVerificador(c) === Number(c[17])) return c
  }
  return null
}

/** Lo que pudo ser la CURP a partir de `i`: 18 caracteres, o 19 si el OCR coló uno de más. */
function candidatas(seguido: string, i: number): string[] {
  const c = [seguido.slice(i, i + 18)]
  const larga = seguido.slice(i, i + 19)
  if (larga.length === 19) for (let k = 0; k < 19; k++) c.push(larga.slice(0, k) + larga.slice(k + 1))
  return c.filter((x) => x.length === 18)
}

/** Mayúsculas sin acentos (la Ñ se queda), como imprime el INE. */
function limpiar(texto: string): string {
  return texto
    .toUpperCase()
    .replace(/Ñ/g, '\u0000')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/\u0000/g, 'Ñ')
}

/** La primera CURP del texto: primero junto a la etiqueta «CURP», luego en cualquier parte. */
export function curpDelTexto(texto: string): string | null {
  const renglones = limpiar(texto).split('\n')
  const conEtiqueta = renglones.filter((r) => r.includes('CURP')).map((r) => r.slice(r.indexOf('CURP') + 4))
  for (const r of [...conEtiqueta, ...renglones]) {
    const seguido = r.replace(/[^A-ZÑ0-9]/g, '')
    for (let i = 0; i + 18 <= seguido.length; i++) {
      for (const c of candidatas(seguido, i)) {
        const curp = corregirCurp(c)
        if (curp) return curp
      }
    }
  }
  return null
}

/** Etiquetas que siguen al nombre en el frente, o que comparten su renglón en otra columna. */
const OTRA_ETIQUETA = /\b(DOMICILIO|SEXO|CLAVE|CURP|FECHA|A[NÑ]O|SECCION|VIGENCIA|ESTADO|MUNICIPIO|LOCALIDAD|EMISION|REGISTRO)\b/

function hastaOtraEtiqueta(renglon: string): string {
  const donde = renglon.search(OTRA_ETIQUETA)
  return donde < 0 ? renglon : renglon.slice(0, donde)
}

/** Las palabras de un nombre: letras, Ñ, apóstrofo y guion; lo demás es ruido del OCR. */
function palabras(renglon: string): string[] {
  return renglon
    .replace(/[^A-ZÑ'\- ]/g, ' ')
    .split(/\s+/)
    .filter((p) => p.length > 1 || p === 'Y')
}

/**
 * El nombre como lo imprime el INE: debajo de «NOMBRE» van el primer apellido, el segundo y los nombres, un renglón
 * cada uno, hasta la siguiente etiqueta. Si viene en el mismo renglón de la etiqueta, también.
 */
export function nombreDelTexto(texto: string): string | null {
  const renglones = limpiar(texto).split('\n')
  const i = renglones.findIndex((r) => /\bNOMBRE\b/.test(r))
  if (i < 0) return null
  const etiqueta = renglones[i] ?? ''
  const partes = palabras(hastaOtraEtiqueta(etiqueta.slice(etiqueta.search(/\bNOMBRE\b/) + 6)))
  for (const r of renglones.slice(i + 1, i + 5)) {
    const antes = hastaOtraEtiqueta(r)
    if (antes.trim().length === 0 && OTRA_ETIQUETA.test(r)) break
    partes.push(...palabras(antes))
  }
  const nombre = partes.join(' ')
  return nombre.length >= 3 ? nombre : null
}

export type DatosFrente = { curp: string | null; nombre: string | null }

export function datosDelFrente(texto: string): DatosFrente {
  return { curp: curpDelTexto(texto), nombre: nombreDelTexto(texto) }
}
