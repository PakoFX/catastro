import { queryOptions, useQuery } from '@tanstack/react-query'
import { Download } from 'lucide-react'

import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { TablaRecibos } from '@/components/recibos/TablaRecibos'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { interpretarError } from '@/lib/api/cliente'
import { getRecibosPredioQueryKey, recibosPredio } from '@/lib/api/endpoints/recibos/recibos'
import type { ReciboPredialOutput } from '@/lib/api/modelos'
import { aniosConRecibos, anioElegido, csvHistorial, descargarTexto, nombreCsv, recibosDelAnio } from '@/lib/historial-predial'

const POR_PAGINA = 100

/** Todo el historial del predio, página por página (el contrato pagina de 100 en 100). */
const historialCompleto = (predio: string) =>
  queryOptions({
    queryKey: [...getRecibosPredioQueryKey(predio), 'completo'] as const,
    queryFn: async ({ signal }) => {
      const todos: ReciboPredialOutput[] = []
      for (let pagina = 1; ; pagina++) {
        const { data } = await recibosPredio(predio, { pagina, por_pagina: POR_PAGINA }, { signal })
        todos.push(...data.elementos)
        if (data.elementos.length < POR_PAGINA || todos.length >= data.total) return todos
      }
    },
  })

/** RF-40: historial del predial de un año, con su descarga en CSV. Sin `predio`, se queda cargando. */
export function HistorialPorAnio({
  predio,
  clave,
  anio,
  onCambiarAnio,
}: {
  predio?: string
  clave?: string | null
  anio?: number
  onCambiarAnio: (anio: number) => void
}) {
  const consulta = useQuery({ ...historialCompleto(predio ?? ''), enabled: !!predio })
  const recibos = consulta.data ?? []
  const anios = aniosConRecibos(recibos)
  const elegido = anioElegido(anios, anio)
  const delAnio = recibosDelAnio(recibos, elegido)
  const cargando = !predio || consulta.isPending

  return (
    <section aria-labelledby="historial" className="flex flex-col gap-4">
      <h2 id="historial" className="sr-only">
        Historial del predial
      </h2>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2.5">
          <Label htmlFor="anio">Año</Label>
          <Select value={elegido?.toString() ?? ''} onValueChange={(v) => onCambiarAnio(Number(v))} disabled={anios.length === 0}>
            <SelectTrigger id="anio" className="w-36">
              <SelectValue placeholder={cargando ? 'Cargando…' : 'Sin recibos'} />
            </SelectTrigger>
            <SelectContent>
              {anios.map((a) => (
                <SelectItem key={a} value={a.toString()}>
                  {a}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <Button
          variant="outline"
          className="h-auto min-h-12 w-full max-w-full whitespace-normal sm:w-auto"
          disabled={elegido === undefined || delAnio.length === 0}
          onClick={() => elegido !== undefined && descargarTexto(csvHistorial(delAnio), nombreCsv(elegido, clave))}
        >
          <Download aria-hidden /> Descargar CSV (tabla de pagos)
        </Button>
      </div>
      <MarcoTabla>
        <TablaRecibos recibos={delAnio} estado={cargando ? 'cargando' : consulta.isError ? interpretarError(consulta.error).message : undefined} />
      </MarcoTabla>
    </section>
  )
}
