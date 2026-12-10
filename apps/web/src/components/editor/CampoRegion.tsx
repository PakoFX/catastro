import { useId, useState } from 'react'
import type { Control, FieldPath, FieldValues } from 'react-hook-form'

import { ListaOpciones } from '@/components/datos/SelectorOpciones'
import { FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import type { RegionManzanaOutput } from '@/lib/api/modelos'
import { etiquetaRegion, filtrarRegiones } from '@/lib/regiones'

/**
 * #490: región de la manzana propuesta. Llega elegida la del lote; se puede cambiar buscando en la lista, que va de la
 * más cercana a la más lejana. El buscador siempre está, para que nada se mueva al usarlo.
 */
export function CampoRegion<T extends FieldValues>({ control, name, regiones }: {
  control: Control<T>
  name: FieldPath<T>
  regiones: readonly RegionManzanaOutput[]
}) {
  const idBusqueda = useId()
  const [busqueda, setBusqueda] = useState('')
  return (
    <FormField
      control={control}
      name={name}
      render={({ field }) => {
        const visibles = filtrarRegiones(regiones, busqueda, field.value)
        return (
          <FormItem>
            <FormLabel>Región</FormLabel>
            <FormControl>
              <ListaOpciones
                valor={field.value}
                opciones={visibles.map((r) => ({ valor: String(r.id), etiqueta: etiquetaRegion(r) }))}
                onCambiar={field.onChange}
                placeholder="Elige una región"
              />
            </FormControl>
            <FormMessage />
            <Label htmlFor={idBusqueda} className="font-normal text-muted-foreground">
              Buscar otra región
            </Label>
            <Input
              id={idBusqueda}
              type="search"
              value={busqueda}
              placeholder="Por ejemplo, 02-28 o 182-2"
              onChange={(e) => setBusqueda(e.target.value)}
            />
            <p role="status" className="min-h-5 text-sd text-muted-foreground">
              {busqueda.trim() ? `${visibles.length} de ${regiones.length} regiones` : ''}
            </p>
          </FormItem>
        )
      }}
    />
  )
}
