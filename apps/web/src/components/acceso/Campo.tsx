import type { ComponentProps, ReactNode } from 'react'
import type { Control, FieldPath, FieldValues } from 'react-hook-form'

import { FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'

/** Campo de texto con etiqueta, ayuda opcional y fila de error reservada. */
export function Campo<T extends FieldValues>({
  control,
  name,
  etiqueta,
  ayuda,
  opcional,
  obligatorio,
  children,
  prefijo,
  sufijo,
  ...input
}: {
  control: Control<T>
  name: FieldPath<T>
  etiqueta: string
  ayuda?: string
  opcional?: boolean
  /** Marca con asterisco un campo que a veces es opcional; los demás son obligatorios sin marca. */
  obligatorio?: boolean
  /** Reemplaza el `Input` (p. ej. `CampoContrasena`); recibe las props del campo vía FormControl. */
  children?: (campo: ComponentProps<'input'>) => ReactNode
} & Omit<ComponentProps<typeof Input>, 'name' | 'children'>) {
  return (
    <FormField
      control={control}
      name={name}
      render={({ field }) => {
        const props = { ...input, ...field, value: field.value ?? '', ...(obligatorio && { 'aria-required': true }) }
        return (
          <FormItem>
            <FormLabel>
              {etiqueta}
              {opcional && <span className="font-normal text-muted-foreground"> (opcional)</span>}
              {obligatorio && <span aria-hidden className="text-destructive"> *</span>}
            </FormLabel>
            <FormControl>{children ? children(props) : <Input {...props} prefijo={prefijo} sufijo={sufijo} />}</FormControl>
            {ayuda && <FormDescription>{ayuda}</FormDescription>}
            <FormMessage />
          </FormItem>
        )
      }}
    />
  )
}
