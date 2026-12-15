import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Popover } from 'radix-ui'
import { useState } from 'react'
import { FileText, MessagesSquare, UserRound } from 'lucide-react'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { Button } from '@/components/ui/button'
import { getAvisosCasosQueryOptions, getConsultasQueryOptions, getSolicitudesSoltarCasosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE } from '@/lib/tramites'

const enlace = 'relative flex min-w-0 flex-col gap-1 rounded-lg py-4 pr-3 pl-11 wrap-anywhere [&>svg]:absolute [&>svg]:top-4 [&>svg]:left-3 [&>svg]:size-5 [&>svg]:text-primary hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring'

export function NotificacionesPersonal({ permisos }: { permisos: string[] }) {
  const [filtro, filtrar] = useState('Todas')
  const puedeRevisar = permisos.includes('documento:revisar:todos') && permisos.includes('tramite:ver:todos')
  // #926: el Director (y el Administrador) ve las solicitudes de los Gestores para soltar casos.
  const decideSoltar = permisos.includes('caso:reasignar:todos')
  const avisos = useQuery(getAvisosCasosQueryOptions({ query: { enabled: puedeRevisar, refetchInterval: 30_000 } }))
  const solicitudes = useQuery(getSolicitudesSoltarCasosQueryOptions({ query: { enabled: decideSoltar, refetchInterval: 30_000 } }))
  // #923: las consultas que le toca contestar al Gestor (las suyas y las libres), arriba de todo.
  const dudas = useQuery(getConsultasQueryOptions({ abiertas: true }, { query: { enabled: puedeRevisar, refetchInterval: 30_000 } }))
  const porContestar = (dudas.data?.data ?? []).filter((c) => c.mia && c.espera_gestor)
  const lista = avisos.data?.data ?? []
  const pedidos = solicitudes.data?.data ?? []
  const pendientes = lista.some((aviso) => aviso.documentos_corregidos)
  const nuevos = lista.some((aviso) => aviso.nuevo)
  const urgentes = lista.some((aviso) => aviso.urgente)
  const consultas = [puedeRevisar && avisos, puedeRevisar && dudas, decideSoltar && solicitudes].filter((c) => !!c)
  const total = lista.length + pedidos.length + porContestar.length
  const grupos = [
    { titulo: 'Todas', cantidad: total },
    { titulo: 'Consultas', cantidad: porContestar.length },
    { titulo: 'Solicitudes', cantidad: pedidos.length },
    { titulo: 'Trámites', cantidad: lista.length },
  ].filter((g) => g.cantidad > 0)
  const activo = grupos.some((g) => g.titulo === filtro) ? filtro : 'Todas'
  const mostrar = (grupo: string) => activo === 'Todas' || activo === grupo
  const resumen = porContestar.length > 0 ? 'hay consultas por contestar' : pedidos.length > 0 ? 'hay solicitudes para soltar casos'
    : pendientes ? 'hay documentos corregidos por revisar' : urgentes ? 'hay casos urgentes' : nuevos ? 'hay trámites nuevos' : 'hay avisos de asignación'

  return (
    <CampanaNotificaciones total={total} descripcion="Abre un aviso para atenderlo en la bandeja o en Consultas."
      aviso={total > 0 ? resumen : undefined}>
        {consultas.length === 0 ? <p>No tienes notificaciones.</p> : consultas.some((c) => c.isError) ? (
          <div className="flex flex-col items-start gap-2">
            <p role="alert">No se pudieron consultar tus notificaciones.</p>
            <Button variant="outline" onClick={() => void Promise.all(consultas.map((c) => c.refetch()))}>Reintentar</Button>
          </div>
        ) : consultas.some((c) => c.isPending) ? (
          <p role="status">Consultando notificaciones…</p>
        ) : total === 0 ? (
          <p>No tienes notificaciones.</p>
        ) : (
          <>
            <div role="group" aria-label="Filtrar avisos" className="flex flex-wrap gap-2">
              {grupos.map(({ titulo, cantidad }) => (
                <Button key={titulo} aria-pressed={activo === titulo} variant={activo === titulo ? 'default' : 'ghost'}
                  className="px-3" onClick={() => filtrar(titulo)}>{titulo} ({cantidad})</Button>
              ))}
            </div>
            <ul className="divide-y divide-border">
              {mostrar('Consultas') && porContestar.map((c) => (
                <li key={`consulta-${c.id}`}>
                  <Popover.Close asChild>
                    <Link to="/personal/consultas/$id" params={{ id: c.id }} className={enlace}>
                      <MessagesSquare aria-hidden />
                      <span className="font-semibold">{c.atrasada ? 'Consulta atrasada' : 'Consulta nueva'} · {c.folio ?? 'general'}</span>
                      <span className="text-sd text-muted-foreground">{c.solicitante ?? 'Un ciudadano'} espera tu respuesta{c.gestor ? '' : '; está libre y la toma quien conteste'}.</span>
                      <span className="text-sd text-muted-foreground">{formatoFecha(c.ultimo_en)}</span>
                    </Link>
                  </Popover.Close>
                </li>
              ))}
              {mostrar('Solicitudes') && pedidos.map((s) => (
                <li key={`soltar-${s.folio}`}>
                  <Popover.Close asChild>
                    <Link to="/personal/bandeja/$folio" params={{ folio: s.folio }} className={enlace}>
                      <UserRound aria-hidden />
                      <span className="font-semibold">Solicitud para soltar · {s.folio}</span>
                      <span className="text-sd text-muted-foreground">{s.gestor}: {s.motivo}</span>
                      <span className="text-sd text-muted-foreground">{formatoFecha(s.pedido_en)}</span>
                    </Link>
                  </Popover.Close>
                </li>
              ))}
              {mostrar('Trámites') && lista.map((aviso) => (
                <li key={`${aviso.folio}-${aviso.documentos_corregidos ?? false}-${aviso.nuevo ?? false}-${aviso.urgente ?? false}`}>
                  <Popover.Close asChild>
                    <Link to="/personal/bandeja/$folio" params={{ folio: aviso.folio }} className={enlace}>
                      <FileText aria-hidden />
                      <span className="font-semibold">
                        {aviso.documentos_corregidos ? 'Documentos corregidos' : aviso.urgente ? 'Caso urgente' : aviso.nuevo ? 'Trámite nuevo'
                          : aviso.soltar_rechazado ? 'No se aprobó soltar el caso' : aviso.recibido ? 'Caso asignado' : 'Cambio de asignación'} · {aviso.folio}
                      </span>
                      <span className="text-sd text-muted-foreground">
                        {aviso.documentos_corregidos
                          ? 'El solicitante envió las correcciones. Abre el expediente para revisarlas.'
                          : aviso.urgente
                            ? `${TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo} · vence el ${formatoDia(aviso.creado_en)}.`
                            : aviso.nuevo
                            ? `${TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo} · ${aviso.recibido ? 'te tocó por reparto.' : 'está libre en la bandeja.'}`
                            : aviso.motivo}
                      </span>
                      {!aviso.urgente && <span className="text-sd text-muted-foreground">{formatoFecha(aviso.creado_en)}</span>}
                    </Link>
                  </Popover.Close>
                </li>
              ))}
            </ul>
          </>
        )}
    </CampanaNotificaciones>
  )
}
