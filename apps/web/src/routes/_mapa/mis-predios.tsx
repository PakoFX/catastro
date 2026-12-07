import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { MapaPredios } from '@/components/mapa/MapaPredios'
import { AccionesMisPredios } from '@/components/predios/AccionesMisPredios'
import { AvisoIdentidad } from '@/components/predios/AvisoIdentidad'
import { AvisoOposiciones } from '@/components/predios/AvisoOposiciones'
import { AvisoTramiteElegido } from '@/components/predios/AvisoTramiteElegido'
import { PermisosDeMisPredios, SeguirPredio } from '@/components/predios/PrediosAjenos'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { HistorialDelPredio } from '@/components/predios/HistorialDelPredio'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { getMisGeometriasQueryKey, getMisGeometriasQueryOptions } from '@/lib/api/endpoints/mapa/mapa'
import { getFichaQueryOptions, getMisPrediosQueryKey, getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { useConsultaMedios } from '@/lib/pantalla'
import { exigirSesion } from '@/lib/sesion-guardia'

// Lo que tapa el panel flotante: a la izquierda en pantalla ancha (25rem + márgenes), abajo en el teléfono (hasta la mitad).
const MARGEN_ANCHO = { top: 0, right: 0, bottom: 0, left: 432 }
const MARGEN_ANGOSTO = { top: 0, right: 0, bottom: 280, left: 0 }

export const Route = createFileRoute('/_mapa/mis-predios')({
  // `tipo`: el trámite que se eligió en «Iniciar trámite» de la portada (punto 3 del profe).
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    tipo: z.enum(['cedula', 'no_adeudo']).optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Mis predios · Catastro Coatzacoalcos' }] }),
  component: MisPredios,
})

function MisPredios() {
  const { predio, tipo } = Route.useSearch()
  const navegar = Route.useNavigate()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  const ancho = useConsultaMedios('(min-width: 64rem)')
  const lista = useQuery(getMisPrediosQueryOptions())
  const geometrias = useQuery(getMisGeometriasQueryOptions())
  const predios = lista.data?.data
  // Sin selección en la URL, se muestra el primero.
  const seleccionado = predio ?? predios?.[0]?.uuid
  const ficha = useQuery({ ...getFichaQueryOptions(seleccionado ?? ''), enabled: !!seleccionado })
  const seleccionar = (uuid: string) => navegar({ search: (s) => ({ ...s, predio: uuid }), replace: true })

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
    <div className="absolute inset-0">
      <MapaPredios
        predios={geometrias.data?.data}
        seleccionado={seleccionado}
        onSeleccionar={seleccionar}
        margen={ancho ? MARGEN_ANCHO : MARGEN_ANGOSTO}
        className="absolute inset-0 rounded-none border-0"
      />
      {/* Capa transparente: deja pasar el ratón al mapa salvo sobre el panel. En el teléfono deja ver el crédito de INEGI. */}
      <div className="pointer-events-none absolute inset-0 z-10 flex flex-col justify-end p-2 pb-8 lg:justify-start lg:p-4">
        <section
          aria-labelledby="titulo-mis-predios"
          className="pointer-events-auto flex max-h-1/2 w-full flex-col gap-4 overflow-y-auto rounded-md border border-border bg-background/95 p-4 shadow-lg backdrop-blur-sm lg:max-h-full lg:w-100 lg:p-5"
        >
          <header className="flex flex-col gap-3">
            <div>
              <h1 id="titulo-mis-predios" className="font-serif text-h2">
                Mis predios
              </h1>
              <p className="text-sd text-muted-foreground">Consulta la ficha de cada predio y ubícalo en el mapa.</p>
            </div>
            <AccionesMisPredios rol={sesion.rol} permisos={sesion.permisos} onSolicitado={iniciado} onVinculado={vinculado} />
          </header>

          {tipo && <AvisoTramiteElegido tipo={tipo} />}
          <AvisoIdentidad />
          <AvisoOposiciones />
          <PermisosDeMisPredios />

          <h2 className="text-sh1 font-semibold">
            Predios {predios && <span className="text-muted-foreground">({predios.length})</span>}
          </h2>
          <ListaMisPredios predios={predios} seleccionado={seleccionado} onSeleccionar={seleccionar} />
          {sesion.rol === 'MOR' && <SeguirPredio />}
          {seleccionado && (
            <FichaPredio ficha={ficha.data?.data} fila={predios?.find((p) => p.uuid === seleccionado)}>
              <TramitesDelPredio
                predio={seleccionado}
                predios={predios ?? []}
                permisos={sesion.permisos}
                onSolicitado={iniciado}
                elegido={tipo}
              />
            </FichaPredio>
          )}
          {seleccionado && <HistorialDelPredio predio={seleccionado} />}
        </section>
      </div>
    </div>
  )
}
