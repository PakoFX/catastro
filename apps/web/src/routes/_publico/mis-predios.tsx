import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { MapaPredios } from '@/components/mapa/MapaPredios'
import { AccionesMisPredios } from '@/components/predios/AccionesMisPredios'
import { AvisoIdentidad } from '@/components/predios/AvisoIdentidad'
import { AvisoOposiciones } from '@/components/predios/AvisoOposiciones'
import { PermisosDeMisPredios, SeguirPredio } from '@/components/predios/PrediosAjenos'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { getMisGeometriasQueryKey, getMisGeometriasQueryOptions } from '@/lib/api/endpoints/mapa/mapa'
import { getFichaQueryOptions, getMisPrediosQueryKey, getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-predios')({
  validateSearch: z.object({ predio: z.uuid().optional().catch(undefined) }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Mis predios · Catastro Coatzacoalcos' }] }),
  component: MisPredios,
})

function MisPredios() {
  const { predio } = Route.useSearch()
  const navegar = Route.useNavigate()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  const lista = useQuery(getMisPrediosQueryOptions())
  const geometrias = useQuery(getMisGeometriasQueryOptions())
  const predios = lista.data?.data
  // Sin selección en la URL, se muestra el primero.
  const seleccionado = predio ?? predios?.[0]?.uuid
  const ficha = useQuery({ ...getFichaQueryOptions(seleccionado ?? ''), enabled: !!seleccionado })
  const seleccionar = (uuid: string) => navegar({ search: { predio: uuid }, replace: true })

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
    navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  async function vinculado(p: MiPredioOutput) {
    await Promise.all([getMisPrediosQueryKey(), getMisGeometriasQueryKey()].map((queryKey) => queryClient.invalidateQueries({ queryKey })))
    seleccionar(p.uuid)
    toast.success('Predio vinculado')
  }

  return (
    <div className="mx-auto flex max-w-7xl flex-col gap-6 px-4 py-8 sm:px-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-serif text-h1">Mis predios</h1>
          <p className="text-b1 text-muted-foreground">Consulta la ficha de cada predio y ubícalo en el mapa.</p>
        </div>
        <AccionesMisPredios rol={sesion.rol} permisos={sesion.permisos} onSolicitado={iniciado} onVinculado={vinculado} />
      </header>

      <AvisoIdentidad />
      <AvisoOposiciones />
      <PermisosDeMisPredios />

      <div className="grid gap-6 lg:grid-cols-[minmax(320px,400px)_1fr]">
        <div className="flex flex-col gap-4 lg:order-none">
          <h2 className="text-sh1 font-semibold">
            Predios {predios && <span className="text-muted-foreground">({predios.length})</span>}
          </h2>
          <ListaMisPredios predios={predios} seleccionado={seleccionado} onSeleccionar={seleccionar} />
          {sesion.rol === 'MOR' && <SeguirPredio />}
          {seleccionado && (
            <FichaPredio ficha={ficha.data?.data} fila={predios?.find((p) => p.uuid === seleccionado)}>
              <TramitesDelPredio predio={seleccionado} predios={predios ?? []} permisos={sesion.permisos} onSolicitado={iniciado} />
            </FichaPredio>
          )}
        </div>
        <MapaPredios
          predios={geometrias.data?.data}
          seleccionado={seleccionado}
          onSeleccionar={seleccionar}
          className="h-[60vh] min-h-96 lg:sticky lg:top-4 lg:h-[calc(100dvh-8rem)]"
        />
      </div>
    </div>
  )
}
