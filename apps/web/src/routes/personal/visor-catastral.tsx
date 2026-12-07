import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { MapPin, Search } from 'lucide-react'
import { useState } from 'react'
import { z } from 'zod'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { MapaMunicipalDirector } from '@/components/mapa/MapaMunicipalDirector'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { HistorialDelPredio } from '@/components/predios/HistorialDelPredio'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { getFichaQueryOptions, getBuscarQueryOptions } from '@/lib/api/endpoints/predios/predios'

export const Route = createFileRoute('/personal/visor-catastral')({
  validateSearch: z.object({
    predio: z.string().optional().catch(undefined),
  }),
  head: () => ({ meta: [{ title: 'Visor Catastral Municipal · Backoffice' }] }),
  component: VisorCatastral,
})

function VisorCatastral() {
  const { predio } = Route.useSearch()
  const navegar = Route.useNavigate()
  const [busqueda, setBusqueda] = useState('')
  const [consultaActiva, setConsultaActiva] = useState('')

  const seleccionar = (uuid: string) => {
    navegar({ search: { predio: uuid }, replace: true })
  }

  const ficha = useQuery({
    ...getFichaQueryOptions(predio ?? ''),
    enabled: !!predio,
  })

  const resultadosBusqueda = useQuery({
    ...getBuscarQueryOptions({ q: consultaActiva, por_pagina: 5 }),
    enabled: consultaActiva.length >= 3,
  })

  const ejecutarBusqueda = (e: React.FormEvent) => {
    e.preventDefault()
    setConsultaActiva(busqueda.trim())
  }

  return (
    <div className="flex flex-col gap-6">
      <EncabezadoPagina
        titulo="Visor Cartográfico Municipal"
        descripcion="Explora todo el municipio de Coatzacoalcos por zonas, colonias, manzanas y predios con información catastral detallada."
      />

      <div className="grid grid-cols-1 gap-6 lg:h-[calc(100dvh-13rem)] lg:grid-cols-[1fr_minmax(360px,420px)]">
        <MapaMunicipalDirector
          predioSeleccionado={predio}
          onSeleccionarPredio={seleccionar}
          className="h-[65vh] min-h-[450px] lg:h-full"
        />

        <aside className="flex flex-col gap-4 overflow-y-auto pr-1">
          <form onSubmit={ejecutarBusqueda} className="flex gap-2">
            <div className="relative flex-1">
              <Search className="absolute left-2.5 top-2.5 size-4 text-muted-foreground" aria-hidden />
              <Input
                type="search"
                placeholder="Buscar clave, calle o propietario..."
                value={busqueda}
                onChange={(e) => setBusqueda(e.target.value)}
                className="pl-8"
              />
            </div>
            <Button type="submit" variant="secondary" size="default">
              Buscar
            </Button>
          </form>

          {consultaActiva && resultadosBusqueda.data?.data && (
            <div className="rounded-md border border-border bg-card p-3 shadow-xs">
              <p className="text-xs font-semibold text-muted-foreground mb-2">
                Resultados ({resultadosBusqueda.data.data.total}):
              </p>
              <ul className="flex flex-col gap-1.5">
                {resultadosBusqueda.data.data.elementos.map((item) => (
                  <li key={item.uuid}>
                    <button
                      type="button"
                      onClick={() => seleccionar(item.uuid)}
                      className="w-full text-left rounded-sm p-2 text-xs hover:bg-secondary/70 transition-colors flex flex-col gap-0.5 border border-transparent hover:border-border"
                    >
                      <span className="font-semibold text-foreground">{item.clave}</span>
                      <span className="text-muted-foreground truncate">
                        {item.calle_frente} {item.numero_postal} · {item.colonia}
                      </span>
                      {item.titular && (
                        <span className="text-primary font-medium text-[11px] truncate">
                          Propietario: {item.titular}
                        </span>
                      )}
                    </button>
                  </li>
                ))}
              </ul>
            </div>
          )}

          {predio ? (
            <div className="flex flex-col gap-2">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-muted-foreground uppercase tracking-wider">
                  Predio seleccionado
                </span>
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={() => navegar({ search: { predio: undefined }, replace: true })}
                  className="h-7 text-xs"
                >
                  Deseleccionar
                </Button>
              </div>
              <FichaPredio ficha={ficha.data?.data} />
              <HistorialDelPredio predio={predio} />
            </div>
          ) : (
            <div className="flex flex-1 flex-col items-center justify-center gap-3 rounded-md border border-dashed border-border bg-card/60 p-8 text-center text-muted-foreground">
              <MapPin className="size-10 stroke-1" aria-hidden />
              <p className="text-sd font-medium">Ningún predio seleccionado</p>
              <p className="text-xs max-w-xs leading-relaxed">
                Navega en el mapa, acércate hasta nivel de calle (z≥16.5) y haz clic en cualquier lote o casa para desplegar aquí toda su información técnica, propietario, avalúo y adeudo.
              </p>
            </div>
          )}
        </aside>
      </div>
    </div>
  )
}
