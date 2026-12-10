import type { Control, FieldPath, FieldValues } from 'react-hook-form'

import { Campo } from '@/components/acceso/Campo'
import { FormField } from '@/components/ui/form'
import { numeroManzana } from '@/lib/regiones'

const MODOS = [
  { valor: 'siguiente', etiqueta: 'Siguiente libre' },
  { valor: 'manual', etiqueta: 'Escribir a mano' },
] as const

/**
 * #490: número de la manzana propuesta. Por omisión, el siguiente libre de la región; también se puede escribir a mano.
 * La caja del número siempre está (deshabilitada en automático) para que nada se mueva al cambiar de modo.
 */
export function CampoNumeroManzana<T extends FieldValues>({ control, modo, numero, siguiente }: {
  control: Control<T>
  modo: FieldPath<T>
  numero: FieldPath<T>
  /** Siguiente número libre de la región elegida; `null` si ya no hay. */
  siguiente: number | null | undefined
}) {
  return (
    <FormField
      control={control}
      name={modo}
      render={({ field }) => (
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-2 text-sm leading-none font-medium">Número de manzana</legend>
          <div className="flex flex-wrap gap-x-6 gap-y-2">
            {MODOS.map((m) => (
              <label key={m.valor} className="flex items-center gap-2 text-b1">
                <input
                  type="radio"
                  name={field.name}
                  value={m.valor}
                  checked={field.value === m.valor}
                  onChange={() => field.onChange(m.valor)}
                  className="size-5 accent-primary"
                />
                {m.etiqueta}
                {m.valor === 'siguiente' && siguiente != null && <span className="font-mono">({numeroManzana(siguiente)})</span>}
              </label>
            ))}
          </div>
          <Campo
            control={control}
            name={numero}
            etiqueta="Número"
            type="number"
            inputMode="numeric"
            min={1}
            max={999}
            step={1}
            disabled={field.value !== 'manual'}
            ayuda={field.value === 'manual' ? 'De 1 a 999; no puede repetirse en la región' : 'El que sigue al más alto de la región'}
          />
        </fieldset>
      )}
    />
  )
}
