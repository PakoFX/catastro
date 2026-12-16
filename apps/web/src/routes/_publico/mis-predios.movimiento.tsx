import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { useRegresar } from '@/components/datos/EnlaceRegreso'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { AvisoMovimientoEnCurso } from '@/components/predios/AvisoMovimientoEnCurso'
import { AvisoSinTramites } from '@/components/predios/AvisoSinTramites'
import { FormularioMovimiento, TEXTOS_MOVIMIENTO } from '@/components/predios/FormularioMovimiento'
import { PaginaAccionPredio } from '@/components/predios/PaginaAccionPredio'
import { Skeleton } from '@/components/ui/skeleton'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { tipoMovimiento } from '@/lib/fichas-servicios'
import { exigirSesion } from '@/lib/sesion-guardia'

// RF-MOV-03/04/05: la fusión, la subdivisión y la baja van en su propia pantalla, como el alta.
export const Route = createFileRoute('/_publico/mis-predios/movimiento')({
  validateSearch: z.object({ tipo: tipoMovimiento, predio: z.uuid() }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios']),
  head: () => ({ meta: [{ title: 'Movimiento del predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaMovimiento /></RequiereIdentidad>,
})

function PaginaMovimiento() {
  const { tipo, predio: uuid } = Route.useSearch()
  const navegar = Route.useNavigate()
  const consulta = useQuery(getMisPrediosQueryOptions())
  const predios = consulta.data?.data ?? []
  const predio = predios.find((p) => p.uuid === uuid)
  const t = TEXTOS_MOVIMIENTO[tipo]
  // #1128: «Cancelar» regresa a la página anterior, como «Volver»; abierta directo, a Trámites del predio.
  const regresar = useRegresar()
  const volver = () => regresar(() => navegar({ to: '/mis-predios/tramites', search: { predio: uuid } }))
  const enlace = 'font-semibold text-primary underline underline-offset-4 focus-visible:outline-2 focus-visible:outline-ring'

  return (
    <PaginaAccionPredio titulo={t.titulo} descripcion={t.descripcion} predioTramites={uuid}>
      {consulta.isError ? <ErrorConsulta consulta={consulta} />
        : consulta.isPending ? <Skeleton className="h-64 rounded-xl" />
        : !predio ? (
          <p role="status" className="text-b1">
            No encontramos ese predio en tu cuenta. <Link to="/mis-predios" className={enlace}>Elige uno en Mis predios</Link>.
          </p>
        ) : predio.impedimento ? (
          <AvisoSinTramites impedimento={predio.impedimento} folio={predio.movimiento_folio} />
        ) : !predio.propio ? (
          <p className="text-b1 text-muted-foreground">Solo el dueño del predio puede pedir fusión, subdivisión o baja.</p>
        ) : predio.movimiento_tipo ? (
          // #641, #1135: un movimiento o un cambio de propietario abierto frena otro.
          <AvisoMovimientoEnCurso folio={predio.movimiento_folio} tipo={predio.movimiento_tipo} para="otro movimiento" />
        ) : (
          <FormularioMovimiento tipo={tipo} predio={predio} predios={predios} onCancelar={volver}
            onSolicitado={(tramite) => {
              toast.success(`Trámite ${tramite.folio} recibido; ${tramite.requisitos.length > 0 ? 'ahora sube tus documentos' : 'ahora acéptalo y envíalo'}`)
              navegar({ to: '/mis-tramites/$folio', params: { folio: tramite.folio } })
            }} />
        )}
    </PaginaAccionPredio>
  )
}
