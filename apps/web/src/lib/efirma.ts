export type ArchivosEfirma = { cer: File; key: File }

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

function derDePem(texto: string): ArrayBuffer | null {
  const m = texto.match(/-----BEGIN ([A-Z0-9 ]+)-----([\s\S]*?)-----END \1-----/)
  const cuerpo = m?.[2]
  if (!cuerpo) return null
  const bin = atob(cuerpo.replace(/\s+/g, ''))
  const out = new Uint8Array(bin.length)
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i)
  return out.buffer
}

async function leerDer(archivo: File): Promise<ArrayBuffer> {
  const buffer = await archivo.arrayBuffer()
  const texto = new TextDecoder().decode(buffer)
  return derDePem(texto) ?? buffer
}

async function importarLlavePrivada(der: ArrayBuffer): Promise<CryptoKey> {
  // FIEL real suele venir cifrada (PKCS#8 encrypted); la demo usa PKCS#8 sin cifrar.
  const formatos: { nombre: 'pkcs8'; algos: Array<RsaHashedImportParams | EcKeyImportParams> }[] = [
    { nombre: 'pkcs8', algos: [{ name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' }] },
    {
      nombre: 'pkcs8',
      algos: [
        { name: 'ECDSA', namedCurve: 'P-256' },
        { name: 'ECDSA', namedCurve: 'P-384' },
        { name: 'ECDSA', namedCurve: 'P-521' },
      ],
    },
  ]
  for (const f of formatos) {
    for (const algo of f.algos) {
      try {
        return await crypto.subtle.importKey(f.nombre, der, algo, false, ['sign'])
      } catch {
        // probar siguiente
      }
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

export async function firmarRetoEfirma(
  archivos: ArchivosEfirma,
  retoBase64: string,
): Promise<{ certificado_der: string; firma: string }> {
  const certDer = await leerDer(archivos.cer)
  const keyDer = await leerDer(archivos.key)
  const llave = await importarLlavePrivada(keyDer)
  const reto = base64ABytes(retoBase64)
  const firma = await crypto.subtle.sign(algoritmoFirma(llave), llave, reto as BufferSource)
  return { certificado_der: base64De(bytesDe(certDer)), firma: base64De(bytesDe(firma)) }
}
