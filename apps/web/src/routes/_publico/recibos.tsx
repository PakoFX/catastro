import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { Map as Mapa } from 'lucide-react'
import { z } from 'zod'

import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { PagarPredial } from '@/components/recibos/PagarPredial'
import { TablaRecibos } from '@/components/recibos/TablaRecibos'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { interpretarError } from '@/lib/api/cliente'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { getRecibosPredioQueryOptions } from '@/lib/api/endpoints/recibos/recibos'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'
import { exigirSesion } from '@/lib/sesion-guardia'

const POR_PAGINA = 6

export const Route = createFileRoute('/_publico/recibos')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).catch(1),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Recibos del predial · Catastro Coatzacoalcos' }] }),
  component: Recibos,
})

const direccion = (p?: MiPredioOutput) =>
  p ? [p.calle_frente && `${p.calle_frente} ${p.numero_postal ?? ''}`.trim(), p.colonia].filter(Boolean).join(', ') || 'Sin dirección' : ''

function Recibos() {
  const { predio, pagina } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const lista = useQuery(getMisPrediosQueryOptions())
  const predios = lista.data?.data
  const uuid = predio ?? predios?.[0]?.uuid
  const actual = predios?.find((p) => p.uuid === uuid)
  const parametros = { pagina, por_pagina: POR_PAGINA }
  const recibos = useQuery({
    ...getRecibosPredioQueryOptions(uuid ?? '', parametros, { query: { placeholderData: (p) => p } }),
    enabled: !!uuid,
  })
  const datos = recibos.data?.data

  if (lista.isSuccess && predios?.length === 0) {
    return (
      <div className="mx-auto flex max-w-[1800px] flex-col gap-4 px-4 py-8 sm:px-6">
        <h1 className="font-serif text-h1">Recibos del predial</h1>
        <p className="text-b1">
          Aún no tienes predios vinculados.{' '}
          <Link to="/mis-predios" search={{}} className="font-semibold text-primary underline">
            Vincula uno
          </Link>{' '}
          para ver aquí su predial.
        </p>
      </div>
    )
  }

  return (
    <div className="mx-auto flex max-w-[1800px] flex-col gap-8 px-4 py-8 sm:px-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div className="flex min-w-0 flex-col gap-2">
          <h1 className="font-serif text-h1">Recibos del predial</h1>
          <p className="min-h-[1.375rem] text-b1 text-muted-foreground">
            {actual && (
              <>
                {direccion(actual)} · clave <span className="font-mono">{formatoClave(actual.clave)}</span>
              </>
            )}
          </p>
        </div>
        <div className="flex w-full flex-col gap-2 sm:w-80">
          <Label htmlFor="vivienda">Vivienda o lote</Label>
          <Select value={uuid ?? ''} onValueChange={(v) => navegar({ search: { predio: v, pagina: 1 } })}>
            <SelectTrigger id="vivienda" className="w-full" aria-describedby="vivienda-ayuda">
              <SelectValue placeholder="Cargando…" />
            </SelectTrigger>
            <SelectContent>
              {predios?.map((p) => (
                <SelectItem key={p.uuid} value={p.uuid}>
                  {direccion(p)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          <span id="vivienda-ayuda" className="min-h-[1.1875rem] text-sd text-muted-foreground">
            {predios && `${predios.length} ${predios.length === 1 ? 'predio vinculado' : 'predios vinculados'}`}
          </span>
        </div>
      </header>

      {uuid && sesion.permisos.includes('pago:pagar:propios') && <PagarPredial key={uuid} predio={uuid} />}

      <section aria-labelledby="historial" className="flex flex-col gap-4">
        <h2 id="historial" className="sr-only">
          Historial del predial
        </h2>
        <MarcoTabla>
          <TablaRecibos
            recibos={datos?.elementos}
            estado={!uuid || recibos.isPending ? 'cargando' : recibos.isError ? interpretarError(recibos.error).message : undefined}
          />
          <Paginacion
            pagina={pagina}
            porPagina={POR_PAGINA}
            total={datos?.total ?? 0}
            nombre="recibos del predial"
            onCambiar={(p) => navegar({ search: { predio: uuid, pagina: p } })}
          />
        </MarcoTabla>
      </section>

      <div>
        <Button asChild variant="ghost">
          <Link to="/mis-predios" search={{ predio: uuid }}>
            <Mapa aria-hidden /> Ver en el mapa
          </Link>
        </Button>
      </div>
    </div>
  )
}
