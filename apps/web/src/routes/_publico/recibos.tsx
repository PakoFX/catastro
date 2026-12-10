import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { Map as Mapa } from 'lucide-react'
import { z } from 'zod'

import faro from '@/assets/banner-recibos-faro.jpg'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { HistorialPorAnio } from '@/components/recibos/HistorialPorAnio'
import { PagarPredial } from '@/components/recibos/PagarPredial'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/recibos')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    anio: z.coerce.number().int().min(1900).max(2999).optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Recibos del predial · Catastro Coatzacoalcos' }] }),
  component: Recibos,
})

const direccion = (p?: MiPredioOutput) =>
  p ? [p.calle_frente && `${p.calle_frente} ${p.numero_postal ?? ''}`.trim(), p.colonia].filter(Boolean).join(', ') || 'Sin dirección' : ''

function Recibos() {
  const { predio, anio } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const lista = useQuery(getMisPrediosQueryOptions())
  const predios = lista.data?.data
  const uuid = predio ?? predios?.[0]?.uuid
  const actual = predios?.find((p) => p.uuid === uuid)

  if (lista.isSuccess && predios?.length === 0) {
    return (
      <div className="mx-auto flex max-w-[1800px] flex-col gap-4 px-4 py-8 sm:px-6">
        <BannerMunicipal foto={faro} />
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
      <BannerMunicipal foto={faro} />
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
          <Select value={uuid ?? ''} onValueChange={(v) => navegar({ search: { predio: v } })}>
            <SelectTrigger disabled={lista.isError} id="vivienda" className="w-full" aria-describedby="vivienda-ayuda">
              <SelectValue placeholder={lista.isError ? 'Lista no disponible' : 'Cargando…'} />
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

      {lista.isError ? <ErrorConsulta consulta={lista} /> : (
        <>
          {sesion.permisos.includes('pago:pagar:propios') && (
            <div className="min-h-40">{uuid && <PagarPredial key={uuid} predio={uuid} />}</div>
          )}

          <HistorialPorAnio
            key={uuid}
            predio={uuid}
            clave={actual?.clave}
            anio={anio}
            onCambiarAnio={(a) => navegar({ search: { predio: uuid, anio: a }, replace: true })}
          />

          <div>
            <Button asChild variant="ghost">
              <Link to="/mis-predios" search={{ predio: uuid }}>
                <Mapa aria-hidden /> Ver en el mapa
              </Link>
            </Button>
          </div>
        </>
      )}
    </div>
  )
}
