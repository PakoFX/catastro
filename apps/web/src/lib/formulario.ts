import type { FieldValues, Path, UseFormReturn } from 'react-hook-form'

import { type ErrorApi, interpretarError } from '@/lib/api/cliente'

/** Pinta los `campos` del problem+json en su campo y deja el resto como error raíz del formulario. */
export function aplicarErrorApi<T extends FieldValues>(form: UseFormReturn<T>, e: unknown): ErrorApi {
  const error = interpretarError(e)
  const campos = Object.entries(error.campos)
  for (const [campo, mensaje] of campos) form.setError(campo as Path<T>, { message: mensaje }, { shouldFocus: true })
  if (campos.length === 0) form.setError('root', { message: error.detalle ?? error.message })
  return error
}
