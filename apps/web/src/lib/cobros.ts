/**
 * #1042: por qué una cantidad de «Proponer cobros» no se puede enviar. Vacía o 0 no es error: ese concepto no se
 * cobra. El servidor aplica la misma regla (`Cobro.Renglones`: entero de 1 al máximo).
 */
export function errorCantidad(cantidad: number | undefined, maximo: number): string | undefined {
  if (cantidad === undefined || cantidad === 0) return undefined
  if (!Number.isInteger(cantidad)) return 'Escribe un número entero, sin decimales.'
  if (cantidad < 0) return 'La cantidad no puede ser negativa.'
  if (cantidad > maximo) return `La cantidad máxima es ${maximo.toLocaleString('es-MX')}.`
  return undefined
}
