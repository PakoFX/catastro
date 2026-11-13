// `BarcodeDetector` es nativo en Chrome/Android y Safari; TypeScript aún no lo trae.
type Detector = { detect: (imagen: ImageBitmapSource) => Promise<{ rawValue: string }[]> }
declare global {
  interface Window {
    BarcodeDetector?: new (opciones: { formats: string[] }) => Detector
  }
}

/**
 * Texto del primer QR de la foto. `undefined` = el navegador no sabe leer QR;
 * `null` = no se encontró ninguno. ponytail: sin librería; si hace falta en
 * escritorio, agregar un decodificador en JS detrás de esta misma función.
 */
export async function leerQr(foto: File): Promise<string | null | undefined> {
  if (!window.BarcodeDetector) return undefined
  try {
    const codigos = await new window.BarcodeDetector({ formats: ['qr_code'] }).detect(await createImageBitmap(foto))
    return codigos[0]?.rawValue ?? null
  } catch {
    return null
  }
}
