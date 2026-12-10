import { useEffect, useId, useState } from 'react'
import { useController, type Control, type FieldPath, type FieldValues, type PathValue } from 'react-hook-form'

import { ListaBuscable, type OpcionBuscable } from '@/components/datos/ListaBuscable'

/**
 * #490: dato que el sistema ya propone (la región del lote, el siguiente número libre). La sugerencia es la opción
 * marcada; «Otra…» abre una lista con buscador para elegir a mano. Mientras se use la sugerencia, el campo la sigue.
 */
export function CampoSugerido<T extends FieldValues>({
  control,
  name,
  titulo,
  sugerida,
  otra,
  opciones,
  buscar,
}: {
  control: Control<T>
  name: FieldPath<T>
  titulo: string
  /** Lo que propone el sistema; sin sugerencia, solo queda elegir a mano. */
  sugerida?: { valor: string; etiqueta: string }
  /** Texto de la opción para elegir a mano, p. ej. «Otra región». */
  otra: string
  opciones: readonly OpcionBuscable[]
  buscar: string
}) {
  const id = useId()
  const { field, fieldState } = useController({ control, name })
  const [aMano, setAMano] = useState(false)
  const manual = aMano || !sugerida
  const { onChange } = field

  useEffect(() => {
    if (!manual && sugerida) onChange(sugerida.valor as PathValue<T, FieldPath<T>>)
  }, [manual, sugerida?.valor, onChange]) // solo cuando cambia el valor sugerido, no el objeto

  const error = fieldState.error?.message
  return (
    <fieldset className="flex flex-col gap-2" aria-describedby={error ? `${id}-error` : undefined}>
      <legend className="mb-2 text-sm leading-none font-medium">{titulo}</legend>
      <label className="flex items-center gap-2 text-b1">
        <input type="radio" name={id} checked={!manual} disabled={!sugerida} onChange={() => setAMano(false)} className="size-5 accent-primary" />
        {sugerida ? sugerida.etiqueta : 'Sin sugerencia'}
      </label>
      <label className="flex items-center gap-2 text-b1">
        <input type="radio" name={id} checked={manual} onChange={() => setAMano(true)} className="size-5 accent-primary" />
        {otra}
      </label>
      {manual && (
        <ListaBuscable
          etiqueta={titulo}
          valor={field.value || undefined}
          opciones={opciones}
          onCambiar={(v) => onChange(v as PathValue<T, FieldPath<T>>)}
          placeholder={`Elige: ${otra.toLowerCase()}`}
          buscar={buscar}
          invalido={!!error}
        />
      )}
      <p id={`${id}-error`} className="min-h-5 text-sd text-destructive">
        {error}
      </p>
    </fieldset>
  )
}
