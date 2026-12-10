import { expect, test } from 'bun:test'
import type { UseFormReturn } from 'react-hook-form'

import { ErrorApi } from './api/cliente'
import { aplicarErrorApi } from './formulario'

/** Lo mínimo de react-hook-form que usa `aplicarErrorApi`: los valores y dónde quedó cada error. */
function formulario(valores: Record<string, string>) {
  const errores: Record<string, string | undefined> = {}
  const form = {
    getValues: () => valores,
    setError: (campo: string, e: { message?: string }) => {
      errores[campo] = e.message
    },
  } as unknown as UseFormReturn<Record<string, string>>
  return { form, errores }
}

test('#490 · un error de un campo que el formulario no tiene se ve como error general', () => {
  const { form, errores } = formulario({ objetivo: '', numero: '', motivo: '' })
  aplicarErrorApi(form, new ErrorApi(422, { title: 'Datos inválidos', campos: { poligono: 'La manzana sale de su región' } }))
  expect(errores).toEqual({ root: 'La manzana sale de su región' })
})

test('#490 · un error de un campo del formulario se queda en su campo', () => {
  const { form, errores } = formulario({ objetivo: '', numero: '', motivo: '' })
  aplicarErrorApi(form, new ErrorApi(422, { title: 'Datos inválidos', campos: { numero: 'Escribe un número de 1 a 999' } }))
  expect(errores).toEqual({ numero: 'Escribe un número de 1 a 999' })
})

test('#490 · sin campos, el detalle del problema va como error general', () => {
  const { form, errores } = formulario({ motivo: '' })
  aplicarErrorApi(form, new ErrorApi(409, { title: 'Conflicto', detail: 'Esta orden ya tiene una propuesta de manzana pendiente' }))
  expect(errores).toEqual({ root: 'Esta orden ya tiene una propuesta de manzana pendiente' })
})
