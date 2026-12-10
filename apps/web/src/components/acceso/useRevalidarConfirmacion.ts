import { useEffect } from 'react'
import type { FieldPath, FieldValues, UseFormReturn } from 'react-hook-form'

/**
 * El formulario solo revisa el campo que cambió: si la confirmación ya dijo «no coinciden» y luego se corrige
 * la contraseña, el aviso se quedaba. Al cambiar la contraseña se revisa otra vez la confirmación, si ya tiene algo.
 */
export function useRevalidarConfirmacion<T extends FieldValues>(form: UseFormReturn<T>, contrasena: FieldPath<T>, confirmacion: FieldPath<T>) {
  useEffect(() => {
    const { unsubscribe } = form.watch((_valores, { name }) => {
      if (name === contrasena && form.getValues(confirmacion)) void form.trigger(confirmacion)
    })
    return unsubscribe
  }, [form, contrasena, confirmacion])
}
