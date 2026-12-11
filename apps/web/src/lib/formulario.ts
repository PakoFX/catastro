import type { FieldValues, Path, UseFormReturn } from 'react-hook-form'

import { type ErrorApi, interpretarError } from '@/lib/api/cliente'

/**
 * Pinta los `campos` del problem+json en su campo y deja el resto como error raíz del formulario. Un campo que el
 * formulario no tiene (p. ej. `poligono` en la propuesta de manzana, #490) también va a la raíz: si no, nadie lo ve.
 */
export function aplicarErrorApi<T extends FieldValues>(form: UseFormReturn<T>, e: unknown): ErrorApi {
  const error = interpretarError(e)
  const conocidos = new Set(Object.keys(form.getValues() ?? {}))
  const campos = Object.entries(error.campos)
  const propios = campos.filter(([campo]) => conocidos.has(campo.split('.')[0]!))
  const ajenos = campos.filter(([campo]) => !conocidos.has(campo.split('.')[0]!)).map(([, mensaje]) => mensaje)
  // Solo el primero recibe el foco: si se le diera a cada uno, al pasar al siguiente el anterior se revalida (modo
  // onTouched) y pierde el error de la API.
  propios.forEach(([campo, mensaje], i) => form.setError(campo as Path<T>, { message: mensaje }, { shouldFocus: i === 0 }))
  if (ajenos.length) form.setError('root', { message: ajenos.join(' ') })
  else if (propios.length === 0) form.setError('root', { message: error.detalle ?? error.message })
  return error
}
