export type ArchivosEfirma = { cer: File; key: File }

const ALGORITMOS_LLAVE: Array<RsaHashedImportParams | EcKeyImportParams> = [
  { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' },
  { name: 'ECDSA', namedCurve: 'P-256' },
  { name: 'ECDSA', namedCurve: 'P-384' },
  { name: 'ECDSA', namedCurve: 'P-521' },
]

function bytesDe(buffer: ArrayBuffer): Uint8Array {
  return new Uint8Array(buffer)
}

function base64De(bytes: Uint8Array): string {
  let bin = ''
  for (const b of bytes) bin += String.fromCharCode(b)
  return btoa(bin)
}

function base64ABytes(valor: string): Uint8Array {
  const bin = atob(valor)
  const out = new Uint8Array(bin.length)
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i)
  return out
}

function bloquePem(texto: string): { etiqueta: string; der: ArrayBuffer } | null {
  const m = texto.match(/-----BEGIN ([A-Z0-9 ]+)-----([\s\S]*?)-----END \1-----/)
  const etiqueta = m?.[1]?.trim()
  const cuerpo = m?.[2]
  if (!etiqueta || !cuerpo) return null
  try {
    const bin = atob(cuerpo.replace(/\s+/g, ''))
    const out = new Uint8Array(bin.length)
    for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i)
    return { etiqueta, der: out.buffer }
  } catch {
    return null
  }
}

async function esLlavePrivadaDer(der: ArrayBuffer): Promise<boolean> {
  for (const algoritmo of ALGORITMOS_LLAVE) {
    try {
      await crypto.subtle.importKey('pkcs8', der, algoritmo, false, ['sign'])
      return true
    } catch {
      continue
    }
  }
  return false
}

async function leerCertificado(archivo: File): Promise<ArrayBuffer> {
  const buffer = await archivo.arrayBuffer()
  const texto = new TextDecoder().decode(buffer)
  if (!texto.includes('-----BEGIN')) {
    if (await esLlavePrivadaDer(buffer)) {
      throw new Error('El archivo .cer es una llave privada. Selecciona tu certificado publico (.cer).')
    }
    return buffer
  }
  const bloque = bloquePem(texto)
  if (!bloque || !bloque.etiqueta.endsWith('CERTIFICATE')) {
    throw new Error('El archivo .cer debe ser un certificado publico (BEGIN CERTIFICATE), no una llave privada.')
  }
  return bloque.der
}

async function leerLlave(archivo: File): Promise<ArrayBuffer> {
  const buffer = await archivo.arrayBuffer()
  const texto = new TextDecoder().decode(buffer)
  if (!texto.includes('-----BEGIN')) return buffer
  const bloque = bloquePem(texto)
  if (!bloque || bloque.etiqueta !== 'PRIVATE KEY') {
    throw new Error('La llave .key debe ser PKCS8 sin cifrar (BEGIN PRIVATE KEY).')
  }
  return bloque.der
}

async function importarLlavePrivada(der: ArrayBuffer): Promise<CryptoKey> {
  // FIEL real suele venir cifrada (PKCS#8 encrypted); la demo usa PKCS#8 sin cifrar.
  for (const algoritmo of ALGORITMOS_LLAVE) {
    try {
      return await crypto.subtle.importKey('pkcs8', der, algoritmo, false, ['sign'])
    } catch {
      // probar siguiente
    }
  }
  throw new Error(
    'No se pudo leer la llave privada. Usa una llave .key PKCS8 sin cifrar (la e.firma FIEL cifrada no es compatible en esta version).',
  )
}

function algoritmoFirma(llave: CryptoKey): AlgorithmIdentifier | RsaPssParams | EcdsaParams {
  if (llave.algorithm.name === 'ECDSA') {
    const named = (llave.algorithm as EcKeyAlgorithm).namedCurve
    const hash = named === 'P-521' ? 'SHA-512' : named === 'P-384' ? 'SHA-384' : 'SHA-256'
    return { name: 'ECDSA', hash }
  }
  return { name: 'RSASSA-PKCS1-v1_5' }
}

function enteroDer(bytes: Uint8Array): Uint8Array {
  let inicio = 0
  while (inicio < bytes.length - 1 && bytes[inicio] === 0) inicio++
  let cuerpo = bytes.subarray(inicio)
  if ((cuerpo[0]! & 0x80) !== 0) {
    const conCero = new Uint8Array(cuerpo.length + 1)
    conCero[0] = 0
    conCero.set(cuerpo, 1)
    cuerpo = conCero
  }
  const out = new Uint8Array(2 + cuerpo.length)
  out[0] = 0x02
  out[1] = cuerpo.length
  out.set(cuerpo, 2)
  return out
}

export function firmaEcdsaADer(firma: Uint8Array): Uint8Array {
  if (firma.length === 0 || firma.length % 2 !== 0) {
    throw new Error('La firma ECDSA no tiene el formato esperado.')
  }
  const mitad = firma.length / 2
  const r = enteroDer(firma.subarray(0, mitad))
  const s = enteroDer(firma.subarray(mitad))
  const contenido = new Uint8Array(r.length + s.length)
  contenido.set(r)
  contenido.set(s, r.length)
  if (contenido.length < 0x80) {
    const out = new Uint8Array(2 + contenido.length)
    out[0] = 0x30
    out[1] = contenido.length
    out.set(contenido, 2)
    return out
  }
  if (contenido.length > 0xff) {
    throw new Error('La firma ECDSA es demasiado grande.')
  }
  const out = new Uint8Array(3 + contenido.length)
  out[0] = 0x30
  out[1] = 0x81
  out[2] = contenido.length
  out.set(contenido, 3)
  return out
}

export async function firmarRetoEfirma(
  archivos: ArchivosEfirma,
  retoBase64: string,
): Promise<{ certificado_der: string; firma: string }> {
  const certDer = await leerCertificado(archivos.cer)
  const keyDer = await leerLlave(archivos.key)
  const llave = await importarLlavePrivada(keyDer)
  const reto = base64ABytes(retoBase64)
  const firma = bytesDe(await crypto.subtle.sign(algoritmoFirma(llave), llave, reto as BufferSource))
  const firmaFinal = llave.algorithm.name === 'ECDSA' ? firmaEcdsaADer(firma) : firma
  return { certificado_der: base64De(bytesDe(certDer)), firma: base64De(firmaFinal) }
}
