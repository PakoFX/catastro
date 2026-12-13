import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { Button } from '@/components/ui/button'
import { DialogClose } from '@/components/ui/dialog'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export function NotificacionesCiudadanas({ puedeConsultar }: { puedeConsultar: boolean }) {
  const avisos = useQuery(getMisTramitesQueryOptions({ estado: 'observaciones', por_pagina: 10 }, {
    query: { enabled: puedeConsultar, refetchInterval: 30_000 },
  }))
  const datos = puedeConsultar ? avisos.data?.data : undefined
  const lista = datos?.elementos ?? []

  return (
    <CampanaNotificaciones descripcion="Aquí aparecen los trámites que necesitan tu atención."
      aviso={lista.length > 0 ? 'hay trámites por corregir' : undefined}>
      {!puedeConsultar ? <p>No tienes notificaciones.</p> : avisos.isError ? (
        <div className="flex flex-col items-start gap-2">
          <p role="alert">No se pudieron consultar tus notificaciones.</p>
          <Button variant="outline" onClick={() => void avisos.refetch()}>Reintentar</Button>
        </div>
      ) : avisos.isPending ? <p role="status">Consultando notificaciones…</p>
        : lista.length === 0 ? <p>No tienes notificaciones.</p> : (
          <ul className="divide-y divide-border">
            {lista.map((tramite) => (
              <li key={tramite.folio}>
                <DialogClose asChild>
                  <Link to="/mis-tramites/$folio" params={{ folio: tramite.folio }}
                    className="flex flex-col gap-1 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                    <span className="font-semibold">Hay observaciones · {tramite.folio}</span>
                    <span className="text-sd text-muted-foreground">{TIPOS_TRAMITE[tramite.tipo] ?? tramite.tipo}. Abre el expediente para ver qué te pidieron corregir y por qué.</span>
                  </Link>
                </DialogClose>
              </li>
            ))}
          </ul>
        )}
      {datos && datos.total > lista.length && (
        <DialogClose asChild><Link to="/mis-tramites" search={{ pagina: 1 }} className="font-semibold text-primary underline">Ver mis trámites</Link></DialogClose>
      )}
    </CampanaNotificaciones>
  )
}
