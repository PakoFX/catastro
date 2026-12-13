import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { PanelLeftClose, PanelLeftOpen } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { z } from 'zod'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { MapaPredios } from '@/components/mapa/MapaPredios'
import { AccionesMisPredios } from '@/components/predios/AccionesMisPredios'
import { AvisoOposiciones } from '@/components/predios/AvisoOposiciones'
import { AvisoTramiteElegido } from '@/components/predios/AvisoTramiteElegido'
import { PermisosDeMisPredios, SeguirPredio } from '@/components/predios/PrediosAjenos'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { HistorialDelPredio } from '@/components/predios/HistorialDelPredio'
import { ListaMisPredios } from '@/components/predios/ListaMisPredios'
import { TramitesDelPredio } from '@/components/predios/TramitesDelPredio'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { getMiIdentidadQueryKey } from '@/lib/api/endpoints/cuentas/cuentas'
import { getMisGeometriasQueryKey, getMisGeometriasQueryOptions } from '@/lib/api/endpoints/mapa/mapa'
import { getFichaQueryOptions, getMisPrediosQueryKey, getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { accionPredio } from '@/lib/asistente'
import { tipoServicio } from '@/lib/fichas-servicios'
import { useConsultaMedios } from '@/lib/pantalla'
import { PERMISOS_MIS_PREDIOS, puedeAbrirServicio } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'
import { exigirSesion } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

// Lo que tapa el panel flotante: a la izquierda en pantalla ancha (25rem + márgenes), abajo en el teléfono (hasta la mitad).
const MARGEN_ANCHO = { top: 0, right: 0, bottom: 0, left: 432 }
const MARGEN_ANGOSTO = { top: 0, right: 0, bottom: 280, left: 0 }
const vistaPredio = z.enum(['ficha', 'tramites', 'historial', 'seguimiento'])

export const Route = createFileRoute('/_mapa/mis-predios')({
  validateSearch: z.object({
    predio: z.uuid().optional().catch(undefined),
    tipo: tipoServicio.optional().catch(undefined),
    vista: vistaPredio.optional().catch(undefined),
    // #955: el asistente llega con la acción que la persona eligió y se abre sola.
    accion: accionPredio.optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, PERMISOS_MIS_PREDIOS),
  head: () => ({ meta: [{ title: 'Mis predios · Catastro Coatzacoalcos' }] }),
  // RF-CTA-16: sin validar la identidad, la cuenta ciudadana ve «Antes valida tu identidad».
  component: () => (
    <RequiereIdentidad>
      <MisPredios />
    </RequiereIdentidad>
  ),
})

function MisPredios() {
  const { predio, tipo: servicio, vista, accion } = Route.useSearch()
  const navegar = Route.useNavigate()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  const tipo = servicio && puedeAbrirServicio(sesion, servicio) ? servicio : undefined
  const [panelVisible, mostrarPanel] = useState(true)
  const ancho = useConsultaMedios('(min-width: 64rem)')
  const lista = useQuery(getMisPrediosQueryOptions())
  const geometrias = useQuery(getMisGeometriasQueryOptions())
  const predios = lista.data?.data
  const vePrediosPropios = sesion.permisos.includes('predio:ver:propios')
  const puedeAgregar = sesion.permisos.includes('tramite:solicitar:propios') || sesion.permisos.includes('predio:vincular:propios')
  // La API de seguimientos exige ver predios propios y reserva la solicitud a personas morales.
  const puedeSeguir = vePrediosPropios && sesion.rol === 'MOR'
  // Al llegar desde una ficha pública se espera que la persona elija el predio; si solo tiene uno, ya va elegido (#955).
  const seleccionado = predio ?? (tipo ? (predios?.length === 1 ? predios[0]?.uuid : undefined) : predios?.[0]?.uuid)
  const vistaActual = vista === 'seguimiento' && !puedeSeguir ? 'ficha' : vista ?? 'ficha'
  const ficha = useQuery({ ...getFichaQueryOptions(seleccionado ?? ''), enabled: !!seleccionado && !tipo })
  const seleccionar = (uuid: string) => navegar({ search: (s) => ({ ...s, predio: uuid }), replace: true })

  function iniciado(t: DetalleTramiteOutput) {
    toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
    navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
  }

  async function vinculado(p: MiPredioOutput) {
    // Vincular puede probar la identidad: sin refrescarla, el aviso «valida tu identidad» se quedaba hasta recargar.
    const claves = [getMisPrediosQueryKey(), getMisGeometriasQueryKey(), getMiIdentidadQueryKey(), consultaSesion().queryKey]
    await Promise.all(claves.map((queryKey) => queryClient.invalidateQueries({ queryKey })))
    seleccionar(p.uuid)
    toast.success('Predio vinculado')
  }

  return (
    <div className="absolute inset-0 grid grid-rows-[minmax(0,1fr)_auto]">
      <MapaPredios
        predios={geometrias.data?.data}
        seleccionado={seleccionado}
        onSeleccionar={seleccionar}
        margen={ancho ? MARGEN_ANCHO : MARGEN_ANGOSTO}
      />
      <AccionesMisPredios
        rol={sesion.rol}
        permisos={sesion.permisos}
        abrir={accion}
        onAbierta={() => navegar({ search: (s) => ({ ...s, accion: undefined }), replace: true })}
        onSolicitado={iniciado}
        onVinculado={vinculado}
      />
      {/* Capa transparente: deja pasar el ratón al mapa salvo sobre el panel. En el teléfono deja ver el crédito de INEGI. */}
      <div className="pointer-events-none absolute inset-0 row-start-1 row-end-2 z-10 flex flex-col justify-end p-2 pb-8 lg:justify-start lg:p-4">
        <section
          aria-labelledby="titulo-mis-predios"
          className={cn(
            'pointer-events-auto max-h-1/2 overflow-y-auto rounded-md border border-border bg-background/95 shadow-lg backdrop-blur-sm lg:max-h-full',
            panelVisible ? 'w-full p-4 lg:w-100 lg:p-5' : 'w-fit self-start',
          )}
        >
          <header className="flex items-start justify-between gap-2">
            <div className={panelVisible ? 'min-w-0' : 'sr-only'}>
              <h1 id="titulo-mis-predios" className="font-serif text-h2">
                Mis predios
              </h1>
              <p className="text-sd text-muted-foreground">Elige un predio en la lista o en el mapa para consultar su ficha, iniciar un trámite o revisar su historial.</p>
            </div>
            <Button type="button" size="sm" variant="ghost"
              className={panelVisible ? undefined : 'bg-primary text-primary-foreground hover:bg-primary/90 hover:text-primary-foreground'}
              aria-label={panelVisible ? 'Ocultar panel de Mis predios' : 'Mostrar panel de Mis predios'}
              aria-expanded={panelVisible} aria-controls="contenido-mis-predios"
              onClick={() => mostrarPanel((visible) => !visible)}>
              {panelVisible ? <PanelLeftClose aria-hidden /> : <PanelLeftOpen aria-hidden />}
              {panelVisible ? 'Ocultar' : 'Mostrar Mis predios'}
            </Button>
          </header>

          <div id="contenido-mis-predios" className={panelVisible ? 'mt-4 flex flex-col gap-4' : 'hidden'}>
          {tipo && <AvisoTramiteElegido tipo={tipo} />}
          {vePrediosPropios && <>
            <AvisoOposiciones />
            <PermisosDeMisPredios />
          </>}

          <div className="flex flex-col gap-2">
            {geometrias.isError && (
              <ErrorPredios mensaje="No se pudo cargar el mapa de tus predios." consulta={geometrias} />
            )}
            {lista.isError ? (
              <ErrorPredios mensaje="No se pudo cargar la lista de predios." consulta={lista} />
            ) : (
              <ListaMisPredios predios={predios} seleccionado={seleccionado}
                puedeAgregar={puedeAgregar} onSeleccionar={seleccionar} />
            )}
          </div>
          {tipo && seleccionado && (
            <TramitesDelPredio predio={seleccionado} predios={predios ?? []} permisos={sesion.permisos} onSolicitado={iniciado} elegido={tipo} />
          )}
          {!tipo && (seleccionado || puedeSeguir) && (
            <Tabs value={vistaActual} onValueChange={(v) => navegar({ search: (s) => ({ ...s, vista: vistaPredio.parse(v) }) })}>
              <TabsList aria-label="Vistas de Mis predios" className="w-full justify-start overflow-x-auto [&_[role=tab]]:shrink-0 [&_[role=tab]]:text-foreground">
                <TabsTrigger value="ficha" disabled={!seleccionado}>Ficha</TabsTrigger>
                <TabsTrigger value="tramites" disabled={!seleccionado}>Trámites</TabsTrigger>
                <TabsTrigger value="historial" disabled={!seleccionado}>Historial</TabsTrigger>
                {puedeSeguir && <TabsTrigger value="seguimiento">Seguimiento</TabsTrigger>}
              </TabsList>
              {seleccionado && (
                <>
                  <TabsContent value="ficha">
                    {ficha.isError ? (
                      <ErrorPredios mensaje="No se pudo cargar la ficha del predio." consulta={ficha} />
                    ) : (
                      <FichaPredio ficha={ficha.data?.data} />
                    )}
                  </TabsContent>
                  <TabsContent value="tramites">
                    <h2 className="sr-only">Trámites del predio</h2>
                    <TramitesDelPredio predio={seleccionado} predios={predios ?? []} permisos={sesion.permisos} onSolicitado={iniciado} />
                  </TabsContent>
                  <TabsContent value="historial" forceMount className="data-[state=inactive]:hidden">
                    <HistorialDelPredio predio={seleccionado} visible={vistaActual === 'historial'} />
                  </TabsContent>
                </>
              )}
              {puedeSeguir && <TabsContent value="seguimiento"><SeguirPredio /></TabsContent>}
            </Tabs>
          )}
          </div>
        </section>
      </div>
    </div>
  )
}

function ErrorPredios({ mensaje, consulta }: {
  mensaje: string
  consulta: { isFetching: boolean; refetch: () => Promise<unknown> }
}) {
  return (
    <div className="flex flex-wrap items-center gap-2 rounded-md border border-border bg-card p-3 text-sd">
      <p role="alert" className="text-destructive">{mensaje}</p>
      <Button size="sm" variant="outline" disabled={consulta.isFetching} onClick={() => void consulta.refetch()}>
        Reintentar
      </Button>
    </div>
  )
}
