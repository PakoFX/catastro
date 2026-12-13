import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { Button } from '@/components/ui/button'
import { DialogClose } from '@/components/ui/dialog'
import { getAvisosCasosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export function NotificacionesPersonal({ permisos }: { permisos: string[] }) {
  const puedeRevisar = permisos.includes('documento:revisar:todos') && permisos.includes('tramite:ver:todos')
  const avisos = useQuery(getAvisosCasosQueryOptions({ query: { enabled: puedeRevisar, refetchInterval: 30_000 } }))
  const lista = avisos.data?.data ?? []
  const pendientes = lista.some((aviso) => aviso.documentos_corregidos)
  const nuevos = lista.some((aviso) => aviso.nuevo)

  return (
    <CampanaNotificaciones descripcion="Consulta los avisos de tu cuenta de Personal."
      aviso={puedeRevisar && lista.length > 0 ? (pendientes ? 'hay documentos corregidos por revisar' : nuevos ? 'hay trámites nuevos' : 'hay avisos de asignación') : undefined}>
        {!puedeRevisar ? <p>No tienes notificaciones.</p> : avisos.isError ? (
          <div className="flex flex-col items-start gap-2">
            <p role="alert">No se pudieron consultar tus notificaciones.</p>
            <Button variant="outline" onClick={() => void avisos.refetch()}>Reintentar</Button>
          </div>
        ) : avisos.isPending ? (
          <p role="status">Consultando notificaciones…</p>
        ) : lista.length === 0 ? (
          <p>No tienes notificaciones.</p>
        ) : (
          <ul className="divide-y divide-border">
            {lista.map((aviso) => (
              <li key={`${aviso.folio}-${aviso.documentos_corregidos ?? false}-${aviso.nuevo ?? false}`}>
                <DialogClose asChild>
                  <Link to="/personal/bandeja/$folio" params={{ folio: aviso.folio }}
                    className="flex flex-col gap-1 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                    <span className="font-semibold">
                      {aviso.documentos_corregidos ? 'Documentos corregidos' : aviso.nuevo ? 'Trámite nuevo' : aviso.recibido ? 'Caso asignado' : 'Cambio de asignación'} · {aviso.folio}
                    </span>
                    <span className="text-sd text-muted-foreground">
                      {aviso.documentos_corregidos
                        ? 'El solicitante envió las correcciones. Abre el expediente para revisarlas.'
                        : aviso.nuevo
                          ? `${TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo} · ${aviso.recibido ? 'te tocó por reparto.' : 'está libre en la bandeja.'}`
                          : aviso.motivo}
                    </span>
                    <span className="text-sd text-muted-foreground">{formatoFecha(aviso.creado_en)}</span>
                  </Link>
                </DialogClose>
              </li>
            ))}
          </ul>
        )}
    </CampanaNotificaciones>
  )
}
