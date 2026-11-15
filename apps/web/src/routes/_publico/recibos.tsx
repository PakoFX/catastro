import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { Info, Map as Mapa } from 'lucide-react'
import { toast } from 'sonner'
import { z } from 'zod'

import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { DialogoSubirRecibo } from '@/components/recibos/DialogoSubirRecibo'
import { DialogoVincularServicio } from '@/components/recibos/DialogoVincularServicio'
import { TablaRecibos } from '@/components/recibos/TablaRecibos'
import { TarjetaServicio } from '@/components/recibos/TarjetaServicio'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { interpretarError } from '@/lib/api/cliente'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { getRecibosPredioQueryKey, getRecibosPredioQueryOptions } from '@/lib/api/endpoints/recibos/recibos'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'
import { SERVICIOS, Servicio } from '@/lib/recibos'
import { exigirSesion } from '@/lib/sesion-guardia'

const POR_PAGINA = 6

export const Route = createFileRoute('/_publico/recibos')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    servicio: Servicio.catch('luz'),
    pagina: z.coerce.number().int().min(1).catch(1),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Recibos de la vivienda · Catastro Coatzacoalcos' }] }),
  component: Recibos,
})

const direccion = (p?: MiPredioOutput) =>
  p ? [p.calle_frente && `${p.calle_frente} ${p.numero_postal ?? ''}`.trim(), p.colonia].filter(Boolean).join(', ') || 'Sin dirección' : ''

function Recibos() {
  const { predio, servicio, pagina } = Route.useSearch()
  const navegar = Route.useNavigate()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  const puedeSubir = sesion.permisos.includes('recibo:subir:propios')
  const lista = useQuery(getMisPrediosQueryOptions())
  const predios = lista.data?.data
  const uuid = predio ?? predios?.[0]?.uuid
  const actual = predios?.find((p) => p.uuid === uuid)
  const parametros = { servicio, pagina, por_pagina: POR_PAGINA }
  const recibos = useQuery({
    ...getRecibosPredioQueryOptions(uuid ?? '', parametros, { query: { placeholderData: (p) => p } }),
    enabled: !!uuid,
  })
  const datos = recibos.data?.data
  const cuentas = datos?.servicios.flatMap((s) => s.cuentas) ?? []
  const refrescar = (mensaje: string) => {
    toast.success(mensaje)
    if (uuid) queryClient.invalidateQueries({ queryKey: getRecibosPredioQueryKey(uuid) })
  }

  if (lista.isSuccess && predios?.length === 0) {
    return (
      <div className="mx-auto flex max-w-7xl flex-col gap-4 px-4 py-8 sm:px-6">
        <h1 className="font-serif text-h1">Recibos de la vivienda</h1>
        <p className="text-b1">
          Aún no tienes predios vinculados.{' '}
          <Link to="/mis-predios" search={{}} className="font-semibold text-primary underline">
            Vincula uno
          </Link>{' '}
          para ver aquí su luz, agua y predial.
        </p>
      </div>
    )
  }

  return (
    <div className="mx-auto flex max-w-7xl flex-col gap-8 px-4 py-8 sm:px-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div className="flex min-w-0 flex-col gap-2">
          <h1 className="font-serif text-h1">Recibos de la vivienda</h1>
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
          <Select value={uuid ?? ''} onValueChange={(v) => navegar({ search: { predio: v, servicio, pagina: 1 } })}>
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

      <div className="flex flex-wrap gap-4">
        {Servicio.options.map((s, i) => (
          <TarjetaServicio
            key={s}
            servicio={s}
            resumen={datos?.servicios[i]}
            activa={s === servicio}
            onClick={() => navegar({ search: { predio: uuid, servicio: s, pagina: 1 } })}
          />
        ))}
      </div>

      <section aria-labelledby="historial" className="flex flex-col gap-4">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <h2 id="historial" className="sr-only">
            Historial de {SERVICIOS[servicio].nombre.toLowerCase()}
          </h2>
          <Tabs value={servicio} onValueChange={(v) => navegar({ search: { predio: uuid, servicio: Servicio.parse(v), pagina: 1 } })}>
            <TabsList>
              {Servicio.options.map((s) => (
                <TabsTrigger key={s} value={s}>
                  {SERVICIOS[s].nombre}
                </TabsTrigger>
              ))}
            </TabsList>
          </Tabs>
          {puedeSubir && uuid && (
            <div className="flex flex-wrap gap-3">
              <DialogoSubirRecibo
                key={`${uuid}-${cuentas.length}`}
                predio={uuid}
                cuentas={cuentas.filter((c) => servicio === 'predial' || c.servicio === servicio)}
                onSubido={() => refrescar('Recibo recibido')}
              />
              <DialogoVincularServicio predio={uuid} onVinculado={() => refrescar('Servicio vinculado')} />
            </div>
          )}
        </div>
        <MarcoTabla>
          <TablaRecibos
            predio={uuid ?? ''}
            recibos={datos?.elementos}
            estado={!uuid || recibos.isPending ? 'cargando' : recibos.isError ? interpretarError(recibos.error).message : undefined}
          />
          <Paginacion
            pagina={pagina}
            porPagina={POR_PAGINA}
            total={datos?.total ?? 0}
            nombre={`recibos de ${SERVICIOS[servicio].nombre.toLowerCase()}`}
            onCambiar={(p) => navegar({ search: { predio: uuid, servicio, pagina: p } })}
          />
        </MarcoTabla>
      </section>

      <Alert>
        <Info aria-hidden />
        <AlertTitle>¿De dónde salen estos datos?</AlertTitle>
        <AlertDescription>
          CFE y CMAS no ofrecen una API pública. Los recibos llegan por archivo de convenio, por carga tuya o capturados en ventanilla; cada uno indica su
          origen. Para pagar luz o agua usa los canales del proveedor.
        </AlertDescription>
      </Alert>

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
