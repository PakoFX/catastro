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

/**
 * #1119: lee el importe que escribe el Gestor (acepta «$1,250.5»). Vacío o 0 no es error: ese concepto no se cobra.
 * Devuelve el importe como lo pide la API («1250.50») o por qué no se puede enviar. El servidor aplica la misma regla
 * (`Cobro.Renglones`: mayor que 0, hasta $999,999.99, con centavos).
 */
export function leerImporte(texto: string): { importe?: string; error?: string } {
  const limpio = texto.replace(/[\s,$]/g, '')
  if (limpio === '' || /^0*(\.0{0,2})?$/.test(limpio)) return {}
  if (!/^\d*(\.\d{1,2})?$/.test(limpio)) return { error: 'Escribe el importe en pesos, con hasta dos decimales.' }
  const [pesos = '', centavos = ''] = limpio.split('.')
  const entero = pesos.replace(/^0+(?=\d)/, '') || '0'
  if (entero.length > 6) return { error: 'El importe máximo de un concepto es $999,999.99.' }
  return { importe: `${entero}.${centavos.padEnd(2, '0')}` }
}
