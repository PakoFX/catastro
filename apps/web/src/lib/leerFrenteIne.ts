import { createWorker } from 'tesseract.js'
import motor from 'tesseract.js-core/tesseract-core-simd-lstm.wasm.js?url'
import trabajador from 'tesseract.js/dist/worker.min.js?url'

import { datosDelFrente, type DatosFrente } from './frenteIne'

// Todo sale de nuestro servidor (por omisión tesseract.js baja el motor y el idioma de un CDN): la foto no sale del
// navegador. El idioma vive en public/ocr; ver LEEME.txt ahí.
const IDIOMA = '/ocr'
const SOLO_LSTM = 1 // OEM.LSTM_ONLY: el modelo que copiamos no trae el motor viejo.

/**
 * Lee el texto de la foto de la INE (frente y reverso unidos) y saca la CURP y el nombre del frente. Tarda unos
 * segundos; quien la llama decide qué hacer si falla.
 */
export async function leerFrenteIne(foto: Blob): Promise<DatosFrente> {
  const ocr = await createWorker('spa', SOLO_LSTM, { workerPath: trabajador, corePath: motor, langPath: IDIOMA, gzip: true })
  try {
    const { data } = await ocr.recognize(foto)
    return datosDelFrente(data.text)
  } finally {
    await ocr.terminate()
  }
}
