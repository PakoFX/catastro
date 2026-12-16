import { useQuery } from '@tanstack/react-query'
import { Link, Navigate, createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import foto from '@/assets/portada-escolleras.webp'
import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { SeccionTramitesDelPredio } from '@/components/predios/SeccionTramitesDelPredio'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { servicioDelPredio, tipoMovimiento } from '@/lib/fichas-servicios'
import { textoVolver, usePaginaAnterior } from '@/lib/pagina-anterior'
import { PERMISOS_MIS_PREDIOS, puedeAbrirServicio } from '@/lib/roles'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/mis-predios/tramites')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(''),
    tipo: servicioDelPredio.optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_PREDIOS),
  head: () => ({ meta: [{ title: 'Trámites del predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaTramites /></RequiereIdentidad>,
})

function PaginaTramites() {
  const { predio, tipo } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const anterior = usePaginaAnterior()
  const predios = useQuery(getMisPrediosQueryOptions()).data?.data ?? []
  const actual = predio === undefined && predios.length === 1 ? predios[0] : predios.find((p) => p.uuid === predio)
  const elegido = tipo && puedeAbrirServicio(sesion, tipo) ? tipo : undefined
  // #1130: con el movimiento ya elegido (ficha, asistente) no se vuelve a elegir: su pantalla es la única confirmación.
  const movimiento = tipoMovimiento.safeParse(elegido).data

  if (movimiento && actual) return <Navigate to="/mis-predios/movimiento" search={{ tipo: movimiento, predio: actual.uuid }} replace />

  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-5 px-4 pt-4 pb-9 sm:gap-8 sm:px-6 sm:pt-5 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-2 sm:gap-3">
        {/* #1046: regresa a la página de la que se llegó y dice cuál; abierta directo, va a Mis predios. #1132: si el
            trámite se eligió en el inicio, regresa a su sección «Trámites en línea» (el navegador recuerda el scroll);
            abierta directo con un trámite elegido, también. */}
        {tipo ? (
          <EnlaceRegreso to="/" hash="tramites" replace={anterior === '/'} usarHistorial={anterior !== '/'} textoRegreso={textoVolver(anterior) ?? 'Regresar'}
            className="min-h-12 gap-2 rounded-md text-b1 underline-offset-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring [&>svg]:size-5">
            Volver a los trámites
          </EnlaceRegreso>
        ) : (
          <EnlaceRegreso to="/mis-predios" search={{ predio: actual?.uuid }} textoRegreso={textoVolver(anterior) ?? 'Regresar'}
            className="min-h-12 gap-2 rounded-md text-b1 underline-offset-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring [&>svg]:size-5">
            Volver a Mis predios
          </EnlaceRegreso>
        )}
        <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-5 text-white sm:px-8 sm:py-8 lg:px-10">
          <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-[75%_center] opacity-45 sm:w-2/3 sm:opacity-80" />
          <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
          <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h0">Trámites del predio</h1>
          <p className="mt-2 max-w-xl text-b1 sm:mt-3">Solicita documentos, consulta recibos o pide un cambio en tu predio.</p>
        </header>
      </div>
      <SeccionTramitesDelPredio predio={predio} elegido={elegido} permisos={sesion.permisos}
        onElegir={(uuid) => movimiento
          ? navegar({ to: '/mis-predios/movimiento', search: { tipo: movimiento, predio: uuid } })
          : navegar({ search: { predio: uuid, tipo: elegido }, replace: true, resetScroll: false })}
        todos={
          <Link to="/mis-predios/tramites" search={{ predio: actual?.uuid }} replace
            className="inline-flex min-h-12 items-center rounded-md font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">
            Ver todos los trámites
          </Link>
        } />
    </div>
  )
}
