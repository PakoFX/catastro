import { notFound } from '@tanstack/react-router'
import { z } from 'zod'

const id = z.coerce.number().int().positive()

/**
 * #648: `params.parse` de las rutas con `$id`. Un id que no es entero positivo (`abc`, `-1`, `0`, `1.5`) es una página
 * que no existe: lanza `notFound()` y se ve el 404. Un error cualquiera aquí salía como `PathParamError` y pantalla 500.
 */
export function idDeRuta(valor: string): number {
  const resultado = id.safeParse(valor)
  if (!resultado.success) throw notFound()
  return resultado.data
}
