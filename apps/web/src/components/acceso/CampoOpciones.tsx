import type { Control, FieldPath, FieldValues } from 'react-hook-form'

import { FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { ListaBuscable } from '@/components/datos/ListaBuscable'
import { ListaOpciones } from '@/components/datos/SelectorOpciones'

/** Lista de opciones con etiqueta y fila de error reservada. */
export function CampoOpciones<T extends FieldValues>({
  control,
  name,
  etiqueta,
  opciones,
  disabled,
}: {
  control: Control<T>
  name: FieldPath<T>
  etiqueta: string
  opciones: { valor: string; etiqueta: string }[]
  disabled?: boolean
}) {
  return (
    <FormField
      control={control}
      name={name}
      render={({ field }) => (
        <FormItem>
          <FormLabel>{etiqueta}</FormLabel>
          <FormControl>
            <ListaOpciones
              valor={field.value}
              opciones={opciones}
              onCambiar={field.onChange}
              disabled={disabled}
              placeholder="Elige una opción"
            />
          </FormControl>
          <FormMessage />
        </FormItem>
      )}
    />
  )
}

/** #696: lista con buscador, para catálogos largos (unas 200 colonias, 150 regiones). */
export function CampoBuscable<T extends FieldValues>({
  control,
  name,
  etiqueta,
  opciones,
}: {
  control: Control<T>
  name: FieldPath<T>
  etiqueta: string
  opciones: { valor: string; etiqueta: string }[]
}) {
  return (
    <FormField
      control={control}
      name={name}
      render={({ field, fieldState }) => (
        <FormItem>
          <FormLabel>{etiqueta}</FormLabel>
          <FormControl>
            <ListaBuscable
              etiqueta={etiqueta}
              valor={field.value}
              opciones={opciones}
              onCambiar={field.onChange}
              placeholder="Elige una opción"
              buscar={`Buscar ${etiqueta.toLowerCase()}`}
              invalido={!!fieldState.error}
            />
          </FormControl>
          <FormMessage />
        </FormItem>
      )}
    />
  )
}

/** Casilla nativa con etiqueta. */
export function CampoCasilla<T extends FieldValues>({ control, name, etiqueta }: { control: Control<T>; name: FieldPath<T>; etiqueta: string }) {
  return (
    <FormField
      control={control}
      name={name}
      render={({ field }) => (
        <FormItem className="flex items-center gap-2">
          <FormControl>
            <input type="checkbox" checked={!!field.value} onChange={(e) => field.onChange(e.target.checked)} className="size-5 accent-primary" />
          </FormControl>
          <FormLabel className="font-normal">{etiqueta}</FormLabel>
        </FormItem>
      )}
    />
  )
}
