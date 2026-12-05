import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { MapaPredios } from '@/components/mapa/MapaPredios'
import { AvisoIdentidad } from '@/components/predios/AvisoIdentidad'
import { AvisoOposiciones } from '@/components/predios/AvisoOposiciones'
import { DialogoAlta } from '@/components/predios/DialogoAlta'
import { DialogoCompra } from '@/components/predios/DialogoCompra'
import { DialogoMovimiento } from '@/components/predios/DialogoMovimiento'
import { DialogoVincular } from '@/components/predios/DialogoVincular'
import { DialogoAltaDeOtro, PermisosDeMisPredios, SeguirPredio } from '@/components/predios/PrediosAjenos'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { Button } from '@/components/ui/button'
import { getMisGeometriasQueryKey, getMisGeometriasQueryOptions } from '@/lib/api/endpoints/mapa/mapa'
import { interpretarError } from '@/lib/api/cliente'
import { useSolicitar } from '@/lib/api/endpoints/tramites/tramites'
import { getFichaQueryOptions, getMisPrediosQueryKey, getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-predios')({
  validateSearch: z.object({ predio: z.uuid().optional().catch(undefined), tipo: z.enum(['cedula', 'no_adeudo']).optional().catch(undefined) }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Mis predios · Catastro Coatzacoalcos' }] }),
  component: MisPredios,
})

function MisPredios() {
  const { predio, tipo } = Route.useSearch()
  const navegar = Route.useNavigate()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  const lista = useQuery(getMisPrediosQueryOptions())
  const geometrias = useQuery(getMisGeometriasQueryOptions())
  const predios = lista.data?.data
  // Sin selección en la URL, se muestra el primero.
  const seleccionado = predio ?? predios?.[0]?.uuid
  const ficha = useQuery({ ...getFichaQueryOptions(seleccionado ?? ''), enabled: !!seleccionado })
  const seleccionar = (uuid: string) => navegar({ search: { predio: uuid, tipo }, replace: true })
  const puedeVincular = sesion.permisos.includes('predio:vincular:propios')
  const puedeAlta = sesion.permisos.includes('tramite:solicitar:propios')
  const solicitar = useSolicitar()

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
    navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  async function pedir(tipo: 'cedula' | 'no_adeudo') {
    if (!seleccionado) return
    try {
      const { data } = await solicitar.mutateAsync({ data: { tipo, predio: seleccionado } })
      toast.success(`Trámite ${data.folio} recibido`)
      navegar({ to: '/mis-tramites/$folio', params: { folio: data.folio } })
    } catch (e) {
      toast.error(interpretarError(e).detalle ?? 'No se pudo iniciar el trámite')
    }
  }

  return (
    <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-6 px-5 py-8 sm:px-8 lg:px-12 2xl:px-16">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-serif text-h1">Mis predios</h1>
          <p className="text-b1 text-muted-foreground">Consulta la ficha de cada predio y ubícalo en el mapa.</p>
        </div>
        <div className="flex flex-wrap gap-3">
          {puedeAlta && (
            <>
              <DialogoAlta onSolicitado={iniciado} />
              <DialogoCompra onSolicitado={iniciado} />
              {sesion.rol === 'MOR' && <DialogoAltaDeOtro onSolicitado={iniciado} />}
            </>
          )}
          {puedeVincular && (
            <DialogoVincular
              onVinculado={async (p) => {
                await Promise.all(
                  [getMisPrediosQueryKey(), getMisGeometriasQueryKey()].map((queryKey) => queryClient.invalidateQueries({ queryKey })),
                )
                seleccionar(p.uuid)
                toast.success('Predio vinculado')
              }}
            />
          )}
        </div>
      </header>

      <AvisoIdentidad />
      <AvisoOposiciones />
      <PermisosDeMisPredios />

      <div className="grid gap-6 lg:grid-cols-[minmax(320px,32%)_minmax(0,1fr)]">
        <div className="flex flex-col gap-4 lg:order-none">
          <h2 className="text-sh1 font-semibold">
            Predios {predios && <span className="text-muted-foreground">({predios.length})</span>}
          </h2>
          <ListaMisPredios predios={predios} seleccionado={seleccionado} onSeleccionar={seleccionar} />
          {sesion.rol === 'MOR' && <SeguirPredio />}
          {seleccionado && (
            <FichaPredio ficha={ficha.data?.data} fila={predios?.find((p) => p.uuid === seleccionado)}>
              <fieldset className="flex flex-col gap-2 rounded-lg border border-border bg-card p-4">
                <legend className="px-1 font-semibold">Selecciona tu trámite</legend>
                <label className="flex cursor-pointer items-center gap-2"><input type="radio" name="tipo-predio-tramite" checked={(tipo ?? 'cedula') === 'cedula'} onChange={() => navegar({ search: { predio: seleccionado, tipo: 'cedula' }, replace: true })} className="size-4 accent-primary" /> Cédula catastral</label>
                <label className="flex cursor-pointer items-center gap-2"><input type="radio" name="tipo-predio-tramite" checked={tipo === 'no_adeudo'} onChange={() => navegar({ search: { predio: seleccionado, tipo: 'no_adeudo' }, replace: true })} className="size-4 accent-primary" /> Constancia de no adeudo</label>
              </fieldset>
              <Button onClick={() => pedir(tipo ?? 'cedula')} disabled={solicitar.isPending}>
                {solicitar.isPending ? 'Iniciando…' : 'Iniciar trámite'}
              </Button>
              <Button asChild variant="outline">
                <Link to="/recibos" search={{ predio: seleccionado, pagina: 1 }}>
                  Recibos del predial
                </Link>
              </Button>
              {puedeAlta &&
                (['fusion', 'subdivision', 'baja'] as const).map((tipo) => (
                  <DialogoMovimiento
                    key={tipo}
                    tipo={tipo}
                    predio={seleccionado}
                    predios={predios ?? []}
                    onSolicitado={iniciado}
                  />
                ))}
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
