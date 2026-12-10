import { prepareZXingModule, readBarcodes } from 'zxing-wasm/reader'
import wasm from 'zxing-wasm/reader/zxing_reader.wasm?url'

import { numerosDelQr, type NumerosIne } from './ine'

// El lector sale de nuestro servidor, no del CDN que trae por omisión: la foto nunca sale del navegador.
prepareZXingModule({ overrides: { locateFile: (ruta: string, base: string) => (ruta.endsWith('.wasm') ? wasm : base + ruta) } })

/**
 * Busca el QR de servicios en la foto de una INE. El reverso trae tres QR, así que se leen todos y se queda el que
 * entendemos. `BarcodeDetector` no existe en Chrome ni Edge para Windows, que es donde trabaja la ventanilla.
 */
export async function leerQrIne(foto: Blob): Promise<NumerosIne | null> {
  const codigos = await readBarcodes(foto, { formats: ['QRCode'], tryHarder: true, maxNumberOfSymbols: 8 })
  return codigos.map((c) => numerosDelQr(c.text)).find((n) => n !== null) ?? null
}
