import { useRef, useState } from 'react'

import { Button } from '@/components/ui/button'
import { FormControl, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import type { ColoniaMapaOutput } from '@/lib/api/modelos'
import { filtrarColonias } from '@/lib/colonias'

export function SelectorColonia({
  colonias,
  value,
  onChange,
  onBlur,
  ref,
  estado,
}: {
  colonias: ColoniaMapaOutput[]
  value?: ColoniaMapaOutput
  onChange: (id: number | null) => void
  onBlur: () => void
  ref: (input: HTMLInputElement | null) => void
  estado?: string
}) {
  const input = useRef<HTMLInputElement>(null)
  const [busqueda, setBusqueda] = useState('')
  const [buscando, setBuscando] = useState(false)
  const resultados = buscando && !value ? filtrarColonias(colonias, busqueda) : []

  return (
    <FormItem>
      <FormLabel>Colonia</FormLabel>
      <div
        className="relative"
        onFocus={() => setBuscando(true)}
        onBlur={(e) => {
          if (e.currentTarget.contains(e.relatedTarget)) return
          setBuscando(false)
          onBlur()
        }}
      >
        <div className="relative">
          <FormControl>
            <Input
              ref={(nodo) => {
                input.current = nodo
                ref(nodo)
              }}
              autoComplete="off"
              placeholder="Busca tu colonia"
              value={value?.nombre ?? busqueda}
              readOnly={!!value}
              className={value ? 'pr-24' : undefined}
              onChange={(e) => {
                setBusqueda(e.target.value)
                setBuscando(true)
              }}
            />
          </FormControl>
          {value && (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              className="absolute inset-y-0 right-1 my-auto"
              aria-label="Cambiar colonia"
              onClick={() => {
                onChange(null)
                input.current?.focus({ preventScroll: true })
                setBuscando(true)
              }}
            >
              Cambiar
            </Button>
          )}
        </div>
        {buscando && !value && (
          <div className="absolute inset-x-0 top-full z-10 mt-1 max-h-40 overflow-y-auto rounded-md border bg-card p-1 shadow-md">
            {resultados.length ? (
              <ul aria-label="Resultados de colonias">
                {resultados.map((colonia) => (
                  <li key={colonia.id}>
                    <Button
                      type="button"
                      variant="ghost"
                      className="h-auto min-h-10 w-full justify-start whitespace-normal text-left"
                      onClick={() => {
                        onChange(colonia.id)
                        setBusqueda('')
                        input.current?.focus({ preventScroll: true })
                        setBuscando(false)
                      }}
                    >
                      {colonia.nombre}
                    </Button>
                  </li>
                ))}
              </ul>
            ) : (
              <p role="status" className="px-3 py-2 text-sd text-muted-foreground">{estado ?? 'No encontramos colonias'}</p>
            )}
          </div>
        )}
      </div>
      <FormMessage />
    </FormItem>
  )
}
