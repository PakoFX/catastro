import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Popover } from 'radix-ui'
import { useState } from 'react'
import { Banknote, FileSignature, FileText, MapPinned, MessagesSquare, UserRound } from 'lucide-react'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { ListaAvisos, MarcarTodas, foliosSinLeer, type Aviso } from '@/components/marco/ListaAvisos'
import { Button } from '@/components/ui/button'
import {
  getAvisosCasosQueryOptions, getCasosPorAutorizarQueryOptions, getCobrosPorAutorizarQueryOptions, getConsultasQueryOptions, getSolicitudesSoltarCasosQueryOptions,
} from '@/lib/api/endpoints/tramites/tramites'
import { formatoDia, formatoFecha, formatoPesos } from '@/lib/formato'
import { TIPOS_TRAMITE } from '@/lib/tramites'
import { MOVIMIENTOS_CON_TRAZO, esAvisoFinal, textoAviso } from '@/lib/avisos-texto'

// #1037, #1051: los avisos llegan solos, también con la pestaña en segundo plano, y al volver a ella.
const VIVO = { refetchInterval: 15_000, refetchIntervalInBackground: true, refetchOnWindowFocus: 'always' } as const

const enlace = 'relative flex min-w-0 flex-col gap-1 rounded-lg py-4 pr-3 pl-11 wrap-anywhere [&>svg]:absolute [&>svg]:top-4 [&>svg]:left-3 [&>svg]:size-5 [&>svg]:text-primary hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring'

export function NotificacionesPersonal({ permisos }: { permisos: string[] }) {
  const [filtro, filtrar] = useState('Todas')
  const puedeRevisar = permisos.includes('documento:revisar:todos') && permisos.includes('tramite:ver:todos')
  // #926: el Director (y el Administrador) ve las solicitudes de los Gestores para soltar casos.
  const decideSoltar = permisos.includes('caso:reasignar:todos')
  // #1037: el Director ve las propuestas de cobro que esperan su decisión.
  const autorizaCobros = permisos.includes('cobro:autorizar:todos')
  const avisos = useQuery(getAvisosCasosQueryOptions({ query: { enabled: puedeRevisar, ...VIVO } }))
  const solicitudes = useQuery(getSolicitudesSoltarCasosQueryOptions({ query: { enabled: decideSoltar, ...VIVO } }))
  const cobros = useQuery(getCobrosPorAutorizarQueryOptions({ query: { enabled: autorizaCobros, ...VIVO } }))
  // #1093: el Director ve los trámites que esperan su firma.
  const firma = permisos.includes('cedula:firmar:todos')
  const porFirmar = useQuery(getCasosPorAutorizarQueryOptions({ query: { enabled: firma, ...VIVO } }))
  // #923: las consultas que le toca contestar al Gestor (las suyas y las libres), arriba de todo.
  const dudas = useQuery(getConsultasQueryOptions({ abiertas: true }, { query: { enabled: puedeRevisar, ...VIVO } }))
  const porContestar = (dudas.data?.data ?? []).filter((c) => c.mia && c.espera_gestor)
  // Kat: sin los avisos de trámites que ya terminaron; solo lo que le pide hacer algo.
  const lista = (avisos.data?.data ?? []).filter((aviso) => !esAvisoFinal(aviso))
  const pedidos = solicitudes.data?.data ?? []
  const propuestas = cobros.data?.data ?? []
  const firmas = porFirmar.data?.data ?? []
  const firmasSinLeer = firmas.filter((c) => !c.leido)
  // #1051: lo que ya abrió se sigue viendo, atenuado, pero no cuenta.
  const sinLeer = lista.filter((aviso) => !aviso.leido)
  const cobrosSinLeer = propuestas.filter((c) => !c.leido)
  const pendientes = sinLeer.some((aviso) => aviso.documentos_corregidos)
  const nuevos = sinLeer.some((aviso) => aviso.nuevo)
  const urgentes = sinLeer.some((aviso) => aviso.urgente)
  const consultas = [puedeRevisar && avisos, puedeRevisar && dudas, decideSoltar && solicitudes, autorizaCobros && cobros, firma && porFirmar]
    .filter((c) => !!c)
  const total = sinLeer.length + pedidos.length + porContestar.length + cobrosSinLeer.length + firmasSinLeer.length
  const hay = lista.length + pedidos.length + porContestar.length + propuestas.length + firmas.length
  const grupos = [
    { titulo: 'Todas', cantidad: total, hay },
    { titulo: 'Consultas', cantidad: porContestar.length, hay: porContestar.length },
    { titulo: 'Solicitudes', cantidad: pedidos.length, hay: pedidos.length },
    { titulo: 'Por firmar', cantidad: firmasSinLeer.length, hay: firmas.length },
    { titulo: 'Cobros', cantidad: cobrosSinLeer.length, hay: propuestas.length },
    { titulo: 'Trámites', cantidad: sinLeer.length, hay: lista.length },
  ].filter((g) => g.hay > 0)
  const activo = grupos.some((g) => g.titulo === filtro) ? filtro : 'Todas'
  const mostrar = (grupo: string) => activo === 'Todas' || activo === grupo
  const resumen = porContestar.length > 0 ? 'hay consultas por contestar' : pedidos.length > 0 ? 'hay solicitudes para soltar casos'
    : firmasSinLeer.length > 0 ? 'hay trámites por firmar' : cobrosSinLeer.length > 0 ? 'hay cobros por autorizar'
    : pendientes ? 'hay correcciones por revisar' : sinLeer.some((a) => a.evento) ? 'hay novedades en tus casos' : urgentes ? 'hay casos urgentes' : nuevos ? 'hay trámites nuevos' : 'hay avisos de asignación'

  // #1120: del más reciente al más viejo; #1117: en dos grupos, «Sin leer» arriba y «Leídas» abajo.
  const hoy = new Date(new Date().setHours(0, 0, 0, 0)).toISOString()
  const elementos: (Aviso & { grupo: string; fecha: string })[] = [
    ...porContestar.map((c) => ({ grupo: 'Consultas', fecha: c.ultimo_en, clave: `consulta-${c.id}`, enlace: (
      <Popover.Close asChild>
        <Link to="/personal/consultas/$id" params={{ id: c.id }} className={enlace}>
          <MessagesSquare aria-hidden />
          <span className="font-semibold">{c.atrasada ? 'Consulta atrasada' : 'Consulta nueva'} · {c.folio ?? 'general'}</span>
          <span className="text-sd text-muted-foreground">{c.solicitante ?? 'Un ciudadano'} espera tu respuesta{c.gestor ? '' : '; está libre y la toma quien conteste'}.</span>
          <span className="text-sd text-muted-foreground">{formatoFecha(c.ultimo_en)}</span>
        </Link>
      </Popover.Close>
    ) })),
    ...pedidos.map((s) => ({ grupo: 'Solicitudes', fecha: s.pedido_en, clave: `soltar-${s.folio}`, enlace: (
      <Popover.Close asChild>
        <Link to="/personal/bandeja/$folio" params={{ folio: s.folio }} className={enlace}>
          <UserRound aria-hidden />
          <span className="font-semibold">Solicitud para soltar · {s.folio}</span>
          <span className="text-sd text-muted-foreground">{s.gestor}: {s.motivo}</span>
          <span className="text-sd text-muted-foreground">{formatoFecha(s.pedido_en)}</span>
        </Link>
      </Popover.Close>
    ) })),
    ...firmas.map((c) => ({ grupo: 'Por firmar', fecha: c.llego_en, clave: `firma-${c.folio}`, folio: c.folio, leido: c.leido, enlace: (
      <Popover.Close asChild>
        <Link to="/personal/bandeja/$folio" params={{ folio: c.folio }} className={enlace}>
          <FileSignature aria-hidden />
          <span className="font-semibold">Por firmar · {c.folio}{c.leido && <span className="sr-only"> (leído)</span>}</span>
          <span className="text-sd text-muted-foreground">
            {TIPOS_TRAMITE[c.tipo] ?? c.tipo}{c.gestor ? ` · lo lleva ${c.gestor}` : ''}.
          </span>
          <span className="text-sd text-muted-foreground">{formatoFecha(c.llego_en)}</span>
        </Link>
      </Popover.Close>
    ) })),
    ...propuestas.map((c) => ({ grupo: 'Cobros', fecha: c.propuesto_en, clave: `cobro-${c.folio}`, folio: c.folio, leido: c.leido, enlace: (
      <Popover.Close asChild>
        <Link to="/personal/bandeja/$folio" params={{ folio: c.folio }} className={enlace}>
          <Banknote aria-hidden />
          <span className="font-semibold">Cobro por autorizar · {c.folio}{c.leido && <span className="sr-only"> (leído)</span>}</span>
          <span className="text-sd text-muted-foreground">
            {TIPOS_TRAMITE[c.tipo] ?? c.tipo} · {formatoPesos(c.monto)}{c.gestor ? ` · lo propuso ${c.gestor}` : ''}.
          </span>
          <span className="text-sd text-muted-foreground">{formatoFecha(c.propuesto_en)}</span>
        </Link>
      </Popover.Close>
    ) })),
    ...lista.map((aviso) => {
      const { titulo, detalle } = textoAviso(aviso)
      // El urgente se avisa cada día: cuenta como de hoy.
      // Pagado un movimiento, el aviso lleva directo al mapa para trazarlo.
      const trazar = aviso.evento === 'pagado' && MOVIMIENTOS_CON_TRAZO.includes(aviso.tipo)
      return { grupo: 'Trámites', fecha: aviso.urgente && !aviso.evento ? hoy : aviso.creado_en, folio: aviso.folio, leido: aviso.leido,
        clave: `${aviso.folio}-${aviso.evento ?? ''}-${aviso.documentos_corregidos ?? false}-${aviso.nuevo ?? false}-${aviso.urgente ?? false}`, enlace: (
        <Popover.Close asChild>
          <Link to="/personal/bandeja/$folio" params={{ folio: aviso.folio }} search={trazar ? { trazar: true } : {}} className={enlace}>
            {trazar ? <MapPinned aria-hidden /> : <FileText aria-hidden />}
            <span className="font-semibold">
              {titulo} · {aviso.folio}
              {aviso.leido && <span className="sr-only"> (leído)</span>}
            </span>
            <span className="text-sd text-muted-foreground">
              {aviso.urgente && !aviso.evento ? `${TIPOS_TRAMITE[aviso.tipo] ?? aviso.tipo} · vence el ${formatoDia(aviso.creado_en)}.` : detalle}
            </span>
            {!aviso.urgente && <span className="text-sd text-muted-foreground">{formatoFecha(aviso.creado_en)}</span>}
          </Link>
        </Popover.Close>
      ) }
    }),
  ].sort((a, b) => Date.parse(b.fecha) - Date.parse(a.fecha))

  return (
    <CampanaNotificaciones total={total} descripcion="Abre un aviso para atenderlo en la bandeja o en Consultas."
      aviso={total > 0 ? resumen : undefined}
      acciones={!consultas.some((c) => c.isError || c.isPending) && <MarcarTodas folios={foliosSinLeer(elementos.filter((e) => mostrar(e.grupo)))} />}>
        {consultas.length === 0 ? <p>No tienes notificaciones.</p> : consultas.some((c) => c.isError) ? (
          <div className="flex flex-col items-start gap-2">
            <p role="alert">No se pudieron consultar tus notificaciones.</p>
            <Button variant="outline" onClick={() => void Promise.all(consultas.map((c) => c.refetch()))}>Reintentar</Button>
          </div>
        ) : consultas.some((c) => c.isPending) ? (
          <p role="status">Consultando notificaciones…</p>
        ) : hay === 0 ? (
          <p>No tienes notificaciones.</p>
        ) : (
          <>
            <div role="group" aria-label="Filtrar avisos" className="flex flex-wrap gap-2">
              {grupos.map(({ titulo, cantidad }) => (
                <Button key={titulo} aria-pressed={activo === titulo} variant={activo === titulo ? 'default' : 'ghost'}
                  className="px-3" onClick={() => filtrar(titulo)}>{titulo} ({cantidad})</Button>
              ))}
            </div>
            <ListaAvisos avisos={elementos.filter((e) => mostrar(e.grupo))} />
          </>
        )}
    </CampanaNotificaciones>
  )
}
