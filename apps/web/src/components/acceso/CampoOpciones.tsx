import type { Control, FieldPath, FieldValues } from 'react-hook-form'

import { FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'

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
          <Select value={field.value} onValueChange={field.onChange} disabled={disabled}>
            <FormControl>
              <SelectTrigger className="w-full">
                <SelectValue placeholder="Elige una opción" />
              </SelectTrigger>
            </FormControl>
            <SelectContent>
              {opciones.map((o) => (
                <SelectItem key={o.valor} value={o.valor}>
                  {o.etiqueta}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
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
