import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Popover } from 'radix-ui'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { Button } from '@/components/ui/button'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export function NotificacionesCiudadanas({ puedeConsultar }: { puedeConsultar: boolean }) {
  const consulta = { query: { enabled: puedeConsultar, refetchInterval: 30_000 } }
  const avisos = useQuery(getMisTramitesQueryOptions({ estado: 'observaciones', por_pagina: 10 }, consulta))
  // El Gestor aprobó el expediente: el ciudadano se entera aquí de que ya puede pagar.
  const porPagar = useQuery(getMisTramitesQueryOptions({ estado: 'por_pagar', por_pagina: 10 }, consulta))
  const datos = puedeConsultar ? avisos.data?.data : undefined
  const pagos = puedeConsultar ? porPagar.data?.data : undefined
  const lista = datos?.elementos ?? []
  const listaPagos = pagos?.elementos ?? []
  const total = lista.length + listaPagos.length
  const error = avisos.isError || porPagar.isError
  const reintentar = () => {
    void avisos.refetch()
    void porPagar.refetch()
  }

  return (
    <CampanaNotificaciones descripcion="Aquí aparecen los trámites que necesitan tu atención."
      aviso={lista.length > 0 ? 'hay trámites por corregir' : listaPagos.length > 0 ? 'hay trámites por pagar' : undefined}>
      {!puedeConsultar ? <p>No tienes notificaciones.</p> : error ? (
        <div className="flex flex-col items-start gap-2">
          <p role="alert">No se pudieron consultar tus notificaciones.</p>
          <Button variant="outline" onClick={reintentar}>Reintentar</Button>
        </div>
      ) : avisos.isPending || porPagar.isPending ? <p role="status">Consultando notificaciones…</p>
        : total === 0 ? <p>No tienes notificaciones.</p> : (
          <ul className="divide-y divide-border">
            {lista.map((tramite) => (
              <li key={tramite.folio}>
                <Popover.Close asChild>
                  <Link to="/mis-tramites/$folio" params={{ folio: tramite.folio }}
                    className="flex flex-col gap-1 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                    <span className="font-semibold">Hay observaciones · {tramite.folio}</span>
                    <span className="text-sd text-muted-foreground">{TIPOS_TRAMITE[tramite.tipo] ?? tramite.tipo}. Abre el expediente para ver qué te pidieron corregir y por qué.</span>
                  </Link>
                </Popover.Close>
              </li>
            ))}
            {listaPagos.map((tramite) => (
              <li key={tramite.folio}>
                <Popover.Close asChild>
                  <Link to="/mis-tramites/$folio/pago" params={{ folio: tramite.folio }}
                    className="flex flex-col gap-1 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                    <span className="font-semibold">Listo para pagar · {tramite.folio}</span>
                    <span className="text-sd text-muted-foreground">{TIPOS_TRAMITE[tramite.tipo] ?? tramite.tipo}. Revisamos tu expediente: paga para que siga tu trámite.</span>
                  </Link>
                </Popover.Close>
              </li>
            ))}
          </ul>
        )}
      {((datos && datos.total > lista.length) || (pagos && pagos.total > listaPagos.length)) && (
        <Popover.Close asChild><Link to="/mis-tramites" search={{ pagina: 1 }} className="font-semibold text-primary underline">Ver mis trámites</Link></Popover.Close>
      )}
    </CampanaNotificaciones>
  )
}
