/** Ancho de cada foto ya unida: alcanza para leer el QR del reverso (12 mm) y pesa mucho menos de 15 MB. */
const ANCHO = 2000

/**
 * Frente y reverso en una sola imagen, uno arriba del otro: el expediente guarda un archivo por documento.
 * Lanza si alguno no es una imagen que el navegador sepa abrir.
 */
export async function unirFotos(frente: Blob, reverso: Blob): Promise<File> {
  const fotos = await Promise.all([createImageBitmap(frente), createImageBitmap(reverso)])
  const medidas = fotos.map((f) => ({ foto: f, ancho: Math.min(f.width, ANCHO), alto: Math.round((f.height * Math.min(f.width, ANCHO)) / f.width) }))
  const lienzo = document.createElement('canvas')
  lienzo.width = Math.max(...medidas.map((m) => m.ancho))
  lienzo.height = medidas.reduce((suma, m) => suma + m.alto, 0)
  const c = lienzo.getContext('2d')
  if (!c) throw new Error('Este navegador no puede unir las fotos')
  c.fillStyle = 'white'
  c.fillRect(0, 0, lienzo.width, lienzo.height)
  let y = 0
  for (const m of medidas) {
    c.drawImage(m.foto, 0, y, m.ancho, m.alto)
    m.foto.close()
    y += m.alto
  }
  const unida = await new Promise<Blob | null>((listo) => lienzo.toBlob(listo, 'image/jpeg', 0.9))
  if (!unida) throw new Error('No se pudieron unir las fotos')
  return new File([unida], 'ine.jpg', { type: 'image/jpeg' })
}
