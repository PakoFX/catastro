import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { CreditCard, Map as Mapa, ReceiptText } from 'lucide-react'
import { useState } from 'react'
import { z } from 'zod'

import faro from '@/assets/banner-recibos-faro.jpg'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { Contenedor } from '@/components/marco/Contenedor'
import { HistorialPorAnio } from '@/components/recibos/HistorialPorAnio'
import { PagarPredial } from '@/components/recibos/PagarPredial'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { getAdeudoPredialQueryOptions } from '@/lib/api/endpoints/recibos/recibos'
import { formatoClave, formatoDireccion } from '@/lib/formato'
import { PERMISOS_MIS_PREDIOS } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/recibos')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    anio: z.coerce.number().int().min(1900).max(2999).optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_PREDIOS),
  head: () => ({ meta: [{ title: 'Pagos del predial · Catastro Coatzacoalcos' }] }),
  // RF-CTA-16: sin validar la identidad, la cuenta ciudadana ve «Antes valida tu identidad».
  component: () => (
    <RequiereIdentidad>
      <Recibos />
    </RequiereIdentidad>
  ),
})

type PestanaPredial = 'por_pagar' | 'historial'

function Recibos() {
  const { predio, anio } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const lista = useQuery(getMisPrediosQueryOptions())
  const predios = lista.data?.data
  const uuid = predio ?? predios?.[0]?.uuid
  const actual = predios?.find((p) => p.uuid === uuid)
  const puedePagar = sesion.permisos.includes('pago:pagar:propios')

  const adeudo = useQuery({ ...getAdeudoPredialQueryOptions(uuid ?? ''), enabled: !!uuid && puedePagar })
  const datosAdeudo = adeudo.data?.data

  const [tabElegida, setTabElegida] = useState<{ predio?: string; tab: PestanaPredial }>()
  const tabPorDefecto: PestanaPredial = !puedePagar || anio !== undefined ? 'historial' : 'por_pagar'
  const tabActiva: PestanaPredial = tabElegida && tabElegida.predio === uuid ? tabElegida.tab : tabPorDefecto

  if (lista.isSuccess && predios?.length === 0) {
    return (
      <Contenedor className="flex flex-col gap-4 py-8">
        <BannerMunicipal foto={faro} />
        <h1 className="font-serif text-h1">Pagos del predial</h1>
        <p className="text-b1">
          Aún no tienes predios vinculados.
          {sesion.permisos.includes('predio:vincular:propios') && (
            <> <Link to="/mis-predios" search={{}} className="font-semibold text-primary underline">Vincula uno</Link> para ver aquí su predial.</>
          )}
        </p>
      </Contenedor>
    )
  }

  return (
    <Contenedor className="flex flex-col gap-6 py-8">
      <BannerMunicipal foto={faro} />
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div className="flex min-w-0 flex-col gap-2">
          <h1 className="font-serif text-h1">Pagos del predial</h1>
          <p className="min-h-[1.375rem] text-b1 text-muted-foreground">
            {actual && (
              <>
                {formatoDireccion(actual)} · clave <span className="font-mono">{formatoClave(actual.clave)}</span>
              </>
            )}
          </p>
        </div>
        <div className="flex w-full flex-col gap-2 sm:w-80">
          <Label htmlFor="vivienda">Vivienda o lote</Label>
          <Select value={uuid ?? ''} onValueChange={(v) => navegar({ search: { predio: v }, resetScroll: false })}>
            <SelectTrigger disabled={lista.isError} id="vivienda" className="w-full" aria-describedby="vivienda-ayuda">
              <SelectValue placeholder={lista.isError ? 'Lista no disponible' : 'Cargando…'} />
            </SelectTrigger>
            <SelectContent>
              {predios?.map((p) => (
                <SelectItem key={p.uuid} value={p.uuid}>
                  {formatoDireccion(p)}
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
          {puedePagar ? (
            <Tabs
              value={tabActiva}
              onValueChange={(v) => setTabElegida({ predio: uuid, tab: v as PestanaPredial })}
              className="gap-4"
            >
              <TabsList aria-label="Secciones de pagos del predial" className="grid h-auto w-full grid-cols-2 rounded-xl border border-border bg-card p-1 shadow-sm sm:w-fit">
                <TabsTrigger
                  value="por_pagar"
                  className="min-h-10 gap-2 rounded-lg px-5 text-b1 font-semibold text-foreground data-[state=active]:bg-primary data-[state=active]:text-primary-foreground data-[state=active]:shadow-sm"
                >
                  <CreditCard aria-hidden className="size-4" />
                  Por pagar{datosAdeudo && datosAdeudo.bimestres.length > 0 ? ` (${datosAdeudo.bimestres.length})` : ''}
                </TabsTrigger>
                <TabsTrigger
                  value="historial"
                  className="min-h-10 gap-2 rounded-lg px-5 text-b1 font-semibold text-foreground data-[state=active]:bg-primary data-[state=active]:text-primary-foreground data-[state=active]:shadow-sm"
                >
                  <ReceiptText aria-hidden className="size-4" />
                  Historial de pagos
                </TabsTrigger>
              </TabsList>

              <TabsContent value="por_pagar">
                {uuid ? <PagarPredial key={`pago-${uuid}`} predio={uuid} /> : <Skeleton className="h-14 w-full" />}
              </TabsContent>

              <TabsContent value="historial">
                <HistorialPorAnio
                  key={uuid}
                  predio={uuid}
                  clave={actual?.clave}
                  anio={anio}
                  onCambiarAnio={(a) => navegar({ search: { predio: uuid, anio: a }, replace: true, resetScroll: false })}
                />
              </TabsContent>
            </Tabs>
          ) : (
            <HistorialPorAnio
              key={uuid}
              predio={uuid}
              clave={actual?.clave}
              anio={anio}
              onCambiarAnio={(a) => navegar({ search: { predio: uuid, anio: a }, replace: true, resetScroll: false })}
            />
          )}

          <div>
            <Button asChild variant="ghost">
              <Link to="/mis-predios" search={{ predio: uuid }}>
                <Mapa aria-hidden /> Ver en el mapa
              </Link>
            </Button>
          </div>
        </>
      )}
    </Contenedor>
  )
}
