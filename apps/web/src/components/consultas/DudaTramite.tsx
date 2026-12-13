import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { Panel } from '@/components/datos/Panel'
import { getConsultasQueryOptions } from '@/lib/api/endpoints/tramites/tramites'

import { ChipConsulta } from './Conversacion'
import { NuevaConsulta } from './NuevaConsulta'

/** #923: «¿Tienes una duda?» en el trámite del ciudadano; la atiende el Gestor que lleva el caso. */
export function DudaTramite({ folio }: { folio: string }) {
  const consultas = useQuery(getConsultasQueryOptions({ abiertas: true }))
  if (!consultas.isSuccess) return null
  const abierta = consultas.data.data.find((c) => c.folio === folio)
  return (
    <Panel titulo="¿Tienes una duda sobre este trámite?" className="min-w-0 gap-3">
      {abierta ? (
        <p className="flex flex-wrap items-center gap-2">
          <ChipConsulta consulta={abierta} personal={false} />
          <Link to="/mis-consultas/$id" params={{ id: abierta.id }} className="font-semibold text-primary underline">Ver tu consulta</Link>
        </p>
      ) : (
        <>
          <p className="text-sd text-muted-foreground">Escríbele al Gestor que lleva tu trámite. Te orienta; no cambia ni resuelve el trámite por aquí.</p>
          <NuevaConsulta folio={folio} />
        </>
      )}
    </Panel>
  )
}
