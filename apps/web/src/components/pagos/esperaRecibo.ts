/** Cada cuánto se pregunta por el recibo oficial mientras el worker lo firma (suele tardar segundos). */
export const CADA_MS = 3_000

/** Si el recibo tarda más que esto, se deja de preguntar y se ofrece «Volver a consultar». */
export const TOPE_MS = 120_000

/** Intervalo de la consulta del pago: solo con el pago confirmado, sin recibo y sin pasar el tope. */
export function intervaloRecibo(pagada: boolean, hayRecibo: boolean, agotada: boolean): number | false {
  return pagada && !hayRecibo && !agotada ? CADA_MS : false
}
