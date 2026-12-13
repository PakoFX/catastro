/** Mancha urbana: extensión de las regiones (AGEB) de la ciudad, `db/inegi/ageb.geojson`. */
export const URBANO: [[number, number], [number, number]] = [[-94.561, 18.076], [-94.346, 18.167]]

/**
 * #912: el zoom con el que la caja cubre todo el mapa (sin franjas de mar o pantano alrededor), entre `piso` y
 * `tope`. Depende del tamaño: un zoom fijo deja la ciudad chica en escritorio o enseña solo un pedazo en el teléfono.
 */
export function zoomMinimo(ancho: number, alto: number, piso: number, tope: number, [[oeste, sur], [este, norte]] = URBANO) {
  const y = (lat: number) => Math.log(Math.tan(Math.PI / 4 + (lat * Math.PI) / 360))
  const porAncho = Math.log2((ancho * 360) / (512 * (este - oeste)))
  const porAlto = Math.log2((alto * 2 * Math.PI) / (512 * (y(norte) - y(sur))))
  return Math.min(Math.max(porAncho, porAlto, piso), tope)
}
