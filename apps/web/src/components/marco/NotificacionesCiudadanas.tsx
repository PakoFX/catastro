import { useQueries, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Popover } from 'radix-ui'

import { CampanaNotificaciones } from '@/components/marco/CampanaNotificaciones'
import { Button } from '@/components/ui/button'
import { getCasoTramiteQueryOptions, getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { ListaAvisos, MarcarTodas, foliosSinLeer, type Aviso } from '@/components/marco/ListaAvisos'
import { llaveAviso, useAvisosLeidos } from '@/lib/avisos-leidos'
import { formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE } from '@/lib/tramites'

/**
 * Lo que la campana avisa al ciudadano: observaciones, trámites que ya puede pagar, emitidos, rechazados y vencidos.
 * Son los mismos cambios por los que le llega un correo, para que no se entere solo por el correo.
 */
const AVISOS = {
  observaciones: { titulo: 'Hay observaciones', texto: 'Abre el expediente para ver qué te pidieron corregir y por qué.' },
  por_pagar: { titulo: 'Ya puedes pagar', texto: 'Tu trámite fue aceptado. Abre el expediente para pagarlo.' },
  emitido: { titulo: 'Tu trámite está listo', texto: 'Ya se emitió. Abre el expediente para descargar tu documento.' },
  rechazado: { titulo: 'Tu trámite fue rechazado', texto: 'Abre el expediente para ver el motivo. Si corresponde, puedes pedirlo de nuevo.' },
  vencido: { titulo: 'Tu trámite venció', texto: 'El plazo terminó sin completarse. Puedes pedirlo de nuevo cuando quieras.' },
} as const

// Dónde puede haber visita (RF-CAS-03, RF-MOV-08): el alta, ya pagada; los demás, en revisión. La constancia no lleva.
const conVisita = (t: { tipo: string; estado: string }) =>
  t.tipo === 'alta' ? t.estado === 'pagado' : t.estado === 'en_revision' && !['no_adeudo', 'predial', 'fusion', 'subdivision'].includes(t.tipo)

export function NotificacionesCiudadanas({ puedeConsultar }: { puedeConsultar: boolean }) {
  // Como la campana del personal: cada 15 s, también con la pestaña en segundo plano y al volver a ella.
  const opciones = { query: { enabled: puedeConsultar, refetchInterval: 15_000, refetchIntervalInBackground: true, refetchOnWindowFocus: 'always' as const } }
  const leidos = useAvisosLeidos(puedeConsultar)
  const observaciones = useQuery(getMisTramitesQueryOptions({ estado: 'observaciones', por_pagina: 10 }, opciones))
  const porPagar = useQuery(getMisTramitesQueryOptions({ estado: 'por_pagar', por_pagina: 10 }, opciones))
  const emitidos = useQuery(getMisTramitesQueryOptions({ estado: 'emitido', por_pagina: 10 }, opciones))
  const rechazados = useQuery(getMisTramitesQueryOptions({ estado: 'rechazado', por_pagina: 10 }, opciones))
  const vencidos = useQuery(getMisTramitesQueryOptions({ estado: 'vencido', por_pagina: 10 }, opciones))
  // #921: la visita al predio también llega a la campana, no solo por correo. Se busca en los trámites que pueden
  // llevarla y se pregunta su caso, cada minuto (cambia poco).
  const pagados = useQuery(getMisTramitesQueryOptions({ estado: 'pagado', por_pagina: 10 }, opciones))
  const enRevision = useQuery(getMisTramitesQueryOptions({ estado: 'en_revision', por_pagina: 10 }, opciones))
  const candidatos = [...(pagados.data?.data.elementos ?? []), ...(enRevision.data?.data.elementos ?? [])].filter(conVisita)
  const casos = useQueries({
    queries: candidatos.map((t) => getCasoTramiteQueryOptions(t.folio, { query: { enabled: puedeConsultar, refetchInterval: 60_000 } })),
  })
  const consultas = [observaciones, porPagar, emitidos, rechazados, vencidos]
  const todas = [...consultas, pagados, enRevision]
  const avisos = {
    isError: todas.some((c) => c.isError),
    isPending: todas.some((c) => c.isPending),
    refetch: () => Promise.all(todas.map((c) => c.refetch())),
  }
  const visitas = candidatos.flatMap((t, i) => {
    const v = casos[i]?.data?.data.visitas.find((x) => x.procede == null && x.programada)
    return v ? [{ ...t, aviso: {
      titulo: 'Programamos una visita',
      texto: `Personal de Catastro irá a tu predio el ${formatoFecha(v.programada)}. Abre el expediente para ver los detalles.`,
    } }] : []
  })
  const lista = puedeConsultar ? [
    ...visitas,
    ...(observaciones.data?.data.elementos ?? []).map((t) => ({ ...t, aviso: AVISOS.observaciones })),
    ...(porPagar.data?.data.elementos ?? []).map((t) => ({ ...t, aviso: AVISOS.por_pagar })),
    ...(emitidos.data?.data.elementos ?? []).map((t) => ({ ...t, aviso: AVISOS.emitido })),
    ...(rechazados.data?.data.elementos ?? []).map((t) => ({ ...t, aviso: AVISOS.rechazado })),
    ...(vencidos.data?.data.elementos ?? []).map((t) => ({ ...t, aviso: AVISOS.vencido })),
  // #1117: Kat pidió lo más reciente arriba: del trámite más nuevo al más viejo, sin agrupar por tipo de aviso.
  ].sort((a, b) => Date.parse(b.fecha_solicitud) - Date.parse(a.fecha_solicitud)) : []
  const total = visitas.length + consultas.reduce((suma, c) => suma + (c.data?.data.total ?? 0), 0)
  // Lo que ya leyó se sigue viendo, en «Leídas», pero ya no enciende la campana.
  const esLeido = (t: { folio: string; estado: string }) => leidos.has(llaveAviso(t.folio, t.estado))
  const sinLeer = lista.filter((t) => !esLeido(t))
  const filas: Aviso[] = lista.map((tramite) => ({
    clave: tramite.folio, folio: tramite.folio, leido: esLeido(tramite), enlace: (
      <Popover.Close asChild>
        <Link to="/mis-tramites/$folio" params={{ folio: tramite.folio }}
          className="flex flex-col gap-1 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
          <span className="font-semibold">{tramite.aviso.titulo} · {tramite.folio}{esLeido(tramite) && <span className="sr-only"> (leído)</span>}</span>
          <span className="text-sd text-muted-foreground">{TIPOS_TRAMITE[tramite.tipo] ?? tramite.tipo}. {tramite.aviso.texto}</span>
        </Link>
      </Popover.Close>
    ),
  }))

  return (
    <CampanaNotificaciones descripcion="Aquí aparecen los trámites que necesitan tu atención."
      aviso={sinLeer.length > 0 ? 'hay trámites que necesitan tu atención' : undefined}
      acciones={puedeConsultar && !avisos.isPending && !avisos.isError && <MarcarTodas folios={foliosSinLeer(filas)} />}>
      {!puedeConsultar ? <p>No tienes notificaciones.</p> : avisos.isError ? (
        <div className="flex flex-col items-start gap-2">
          <p role="alert">No se pudieron consultar tus notificaciones.</p>
          <Button variant="outline" onClick={() => void avisos.refetch()}>Reintentar</Button>
        </div>
      ) : avisos.isPending ? <p role="status">Consultando notificaciones…</p>
        : lista.length === 0 ? <p>No tienes notificaciones.</p> : (
          <ListaAvisos avisos={filas} />
        )}
      {puedeConsultar && total > lista.length && (
        <Popover.Close asChild><Link to="/mis-tramites" search={{ pagina: 1 }} className="font-semibold text-primary underline">Ver mis trámites</Link></Popover.Close>
      )}
    </CampanaNotificaciones>
  )
}
