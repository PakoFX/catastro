import { useQueries, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Inbox, UserCheck } from 'lucide-react'
import type { ReactNode } from 'react'

import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Indicador } from '@/components/datos/Indicador'
import { Panel } from '@/components/datos/Panel'
import { Skeleton } from '@/components/ui/skeleton'
import { getPropuestasValorQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getIdentidadesQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { getCobrosTramiteQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { getAvisosCasosQueryOptions, getBandejaQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { ResumenTramiteOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE, textoPlazo } from '@/lib/tramites'

const TAMANO_BANDEJA = 100
const CASOS_VISIBLES = 5
const COBROS_A_CONSULTAR = 8
const DIAS_PARA_AVISAR = 3
const TIPOS_CON_COBROS = ['alta', 'fusion', 'subdivision']

const enlace = 'w-fit font-semibold text-primary underline underline-offset-4 focus-visible:rounded-sm focus-visible:outline-2 focus-visible:outline-ring'

export function TableroTramites({ rol, permisos }: { rol: 'GES' | 'DIR' | 'ADM'; permisos: string[] }) {
  const gestor = rol === 'GES'
  const director = rol === 'DIR'
  const puedeTrazar = gestor && permisos.includes('predio:trazar:ot')
  const puedeAutorizarTrazo = director && permisos.includes('movimiento:autorizar:todos')
  const puedeFirmar = director && permisos.includes('cedula:firmar:todos')
  const puedeAutorizarCobro = director && permisos.includes('cobro:autorizar:todos')
  const puedeAutorizarValores = director && permisos.includes('valor:autorizar:todos')
  const bandeja = useQuery(getBandejaQueryOptions({
    caso: gestor ? 'mios' : undefined,
    abiertos: true,
    pagina: 1,
    por_pagina: TAMANO_BANDEJA,
  }))
  const casos = bandeja.data?.data.elementos ?? []
  // #685: el Gestor ve cuántos casos esperan a alguien y cuántas identidades, sin abrir cada pantalla.
  const libres = useQuery({ ...getBandejaQueryOptions({ caso: 'libres', abiertos: true, pagina: 1, por_pagina: 1 }), enabled: gestor })
  const validaIdentidades = gestor && permisos.includes('identidad:validar:todos')
  const identidades = useQuery({ ...getIdentidadesQueryOptions(), enabled: validaIdentidades })
  const hayMasCasos = (bandeja.data?.data.total ?? 0) > casos.length
  const candidatos = puedeAutorizarCobro
    ? casos.filter((t) => TIPOS_CON_COBROS.includes(t.tipo) && ['en_revision', 'por_autorizar'].includes(t.estado))
    : []
  // La bandeja no trae el estado del cobro. Solo se consultan los candidatos recientes del resumen.
  const recientes = candidatos.slice(0, COBROS_A_CONSULTAR)
  const cobros = useQueries({ queries: recientes.map((t) => getCobrosTramiteQueryOptions(t.folio)) })

  if (bandeja.isError) return <ErrorConsulta consulta={bandeja} />
  if (bandeja.isPending) {
    return (
      <section aria-label="Cargando bandeja de trabajo" aria-busy="true" className="grid gap-4 sm:grid-cols-2">
        <Skeleton className="h-32" />
        <Skeleton className="h-32" />
      </section>
    )
  }

  const porPlazo = [...casos].sort((a, b) => (a.dias_habiles ?? Infinity) - (b.dias_habiles ?? Infinity))
  const porVencer = casos.filter((t) => t.dias_habiles != null && (gestor ? t.dias_habiles <= DIAS_PARA_AVISAR : t.dias_habiles < 0))
    .sort((a, b) => (a.dias_habiles ?? 0) - (b.dias_habiles ?? 0))
  const pendientesCobro = recientes.filter((_, i) => cobros[i]?.data?.data.propuesta?.estado === 'por_autorizar')
  const errorCobros = cobros.find((q) => q.isError)

  return (
    <section aria-label="Bandeja de trabajo" className="flex flex-col gap-3">
      {gestor && (
        <ul aria-label="Pendientes del equipo" className="grid gap-4 sm:grid-cols-2">
          <li>
            <Link to="/personal/bandeja" search={{ caso: 'libres', pagina: 1 }} className="block h-full rounded-xl focus-visible:outline-2 focus-visible:outline-ring">
              <Indicador titulo="Casos libres" valor={libres.data?.data.total} icono={Inbox} detalle="Nadie los ha tomado" />
            </Link>
          </li>
          {validaIdentidades && (
            <li>
              <Link to="/personal/identidades" search={{}} className="block h-full rounded-xl focus-visible:outline-2 focus-visible:outline-ring">
                <Indicador titulo="Identidades por validar" valor={identidades.data?.data.length} icono={UserCheck} detalle="Cuentas que mandaron sus documentos" />
              </Link>
            </li>
          )}
        </ul>
      )}
      <div className="grid items-start gap-4 sm:grid-cols-2">
        {/* #685: para el Gestor, lo que vence va primero y a todo lo ancho. */}
        {gestor && (
          <Bloque titulo="Vencen pronto o ya vencieron" casos={porVencer} className="sm:col-span-2"
            vacio="No tienes casos próximos a vencer ni vencidos." mostrarPlazo />
        )}
        {rol === 'ADM' && (
          <Bloque titulo="Casos recientes" casos={casos} vacio="No hay casos abiertos.">
            <div className="flex flex-wrap gap-x-4 gap-y-2">
              {!hayMasCasos && <Link to="/personal/bandeja" search={{ pagina: 1 }} className={enlace}>Ver bandeja de trámites</Link>}
              <Link to="/personal/bandeja" search={{ caso: 'libres', pagina: 1 }} className={enlace}>Ver casos sin asignar</Link>
            </div>
          </Bloque>
        )}
        {gestor && (
          <>
            <Bloque titulo="Mis casos abiertos" casos={porPlazo} vacio="No tienes casos abiertos asignados." mostrarPlazo>
              <Link to="/personal/bandeja" search={{ caso: 'mios', pagina: 1 }} className={enlace}>Mis casos</Link>
            </Bloque>
            {puedeTrazar && (
              <Bloque titulo="Órdenes por trazar" casos={casos.filter((t) => t.orden && ['abierta', 'en_trazo', 'devuelta'].includes(t.orden.estado))}
                vacio="No tienes órdenes por trazar." destino="orden">
                <Link to="/personal/ordenes" search={{}} className={enlace}>Órdenes de trabajo</Link>
              </Bloque>
            )}
            <AvisosDeCasos />
            <Bloque titulo="Devueltos por Dirección" casos={casos.filter((t) => t.devolucion)} vacio="No tienes casos devueltos." mostrarMotivo />
          </>
        )}
        {puedeAutorizarCobro && (
          <Bloque titulo="Cobros por autorizar" casos={pendientesCobro}
            vacio={cobros.some((q) => q.isPending) || errorCobros ? undefined : 'No hay cobros pendientes en los casos revisados.'}>
            {cobros.some((q) => q.isPending) && <p role="status" className="text-sd text-muted-foreground">Consultando cobros…</p>}
            {errorCobros && <ErrorConsulta consulta={errorCobros} />}
            {candidatos.length > COBROS_A_CONSULTAR && <p className="text-sd text-muted-foreground">Se verificaron hasta {COBROS_A_CONSULTAR} casos recientes.</p>}
            <Link to="/personal/bandeja" search={{ pagina: 1 }} className={enlace}>Consultar cobros en la bandeja</Link>
          </Bloque>
        )}
        {puedeAutorizarTrazo && (
          <Bloque titulo="Órdenes por autorizar" casos={casos.filter((t) => t.orden?.estado === 'por_autorizar')}
            vacio="No hay órdenes por autorizar." destino="orden">
            <Link to="/personal/ordenes" search={{ estado: 'por_autorizar' }} className={enlace}>Ver órdenes por autorizar</Link>
          </Bloque>
        )}
        {puedeAutorizarValores && <PropuestasPorAutorizar />}
        {puedeFirmar && (
          <Bloque titulo="Documentos por firmar" casos={casos.filter((t) => t.estado === 'por_autorizar' && ['cedula', 'no_adeudo'].includes(t.tipo))}
            vacio="No hay documentos por firmar.">
            <Link to="/personal/bandeja" search={{ estado: 'por_autorizar', pagina: 1 }} className={enlace}>Ver trámites por autorizar</Link>
          </Bloque>
        )}
        {!gestor && <Bloque titulo="Casos vencidos" casos={porVencer} vacio="No hay casos vencidos." mostrarPlazo />}
      </div>
      {hayMasCasos && (
        <p className="text-sd text-muted-foreground">Resumen de los {casos.length} casos más recientes. <Link to="/personal/bandeja"
          search={{ caso: gestor ? 'mios' : undefined, pagina: 1 }} className={enlace}>Consultar la bandeja completa</Link>.</p>
      )}
    </section>
  )
}

/** #683: lo que le asignaron o le quitaron al Gestor en los últimos días, con quién y por qué. */
function AvisosDeCasos() {
  const avisos = useQuery(getAvisosCasosQueryOptions())
  const lista = avisos.data?.data ?? []
  return (
    <Panel titulo="Asignaciones recientes" className="min-w-0">
      {avisos.isError ? <p className="text-sd text-muted-foreground">No se pudieron consultar tus asignaciones.</p>
        : avisos.isPending ? <p role="status" className="text-sd text-muted-foreground">Consultando asignaciones…</p>
          : lista.length > 0 ? (
            <ul className="divide-y divide-border">
              {lista.map((a) => (
                <li key={a.folio} className="flex min-w-0 flex-col gap-1 py-2 text-sd">
                  <Link to="/personal/bandeja/$folio" params={{ folio: a.folio }} className={enlace}>{a.folio}</Link>
                  <p className="font-semibold">
                    {a.recibido ? `Te lo asignó ${a.por ?? 'el reparto automático'}` : a.lleva ? `Ahora lo lleva ${a.lleva}` : 'Ya no lo llevas: está libre'}
                  </p>
                  {a.motivo && <p className="wrap-anywhere">{a.motivo}</p>}
                  <p className="text-muted-foreground">{formatoFecha(a.creado_en)}</p>
                </li>
              ))}
            </ul>
          ) : <p className="text-sd text-muted-foreground">Nadie te ha asignado ni quitado casos en los últimos 3 días.</p>}
    </Panel>
  )
}

/** #496: el Director ve aquí las propuestas de zonas, valores y manzanas que esperan su decisión. */
function PropuestasPorAutorizar() {
  const propuestas = useQuery(getPropuestasValorQueryOptions({ estado: 'por_autorizar' }))
  // Las que propuso él mismo no las puede decidir (`mia`): no son pendientes suyas.
  const lista = (propuestas.data?.data ?? []).filter((p) => !p.mia)
  return (
    <Panel titulo="Zonas y valores por autorizar" className="min-w-0">
      {propuestas.isError ? <ErrorConsulta consulta={propuestas} />
        : propuestas.isPending ? <p role="status" className="text-sd text-muted-foreground">Consultando propuestas…</p>
          : lista.length > 0 ? (
            <ul className="divide-y divide-border">
              {lista.slice(0, CASOS_VISIBLES).map((p) => (
                <li key={p.id} className="wrap-anywhere py-2 text-sd">{p.descripcion}</li>
              ))}
            </ul>
          ) : <p className="text-sd text-muted-foreground">No hay propuestas por autorizar.</p>}
      {lista.length > CASOS_VISIBLES && <p className="text-sd text-muted-foreground">Y {lista.length - CASOS_VISIBLES} más.</p>}
      <Link to="/personal/valores" search={{ estado: 'por_autorizar' }} className={enlace}>
        {lista.length > 0 ? `Revisar ${lista.length === 1 ? 'la propuesta' : `las ${lista.length} propuestas`}` : 'Zonas y valores'}
      </Link>
    </Panel>
  )
}

function Bloque({ titulo, casos, vacio, destino = 'caso', mostrarMotivo, mostrarPlazo, className, children }: {
  titulo: string
  casos: ResumenTramiteOutput[]
  vacio?: string
  destino?: 'caso' | 'orden'
  mostrarMotivo?: boolean
  mostrarPlazo?: boolean
  className?: string
  children?: ReactNode
}) {
  return (
    <Panel titulo={titulo} className={className ? `min-w-0 ${className}` : 'min-w-0'}>
      {casos.length > 0 ? (
        <ul className="divide-y divide-border">
          {casos.slice(0, CASOS_VISIBLES).map((t) => (
            <li key={t.folio} className="flex min-w-0 flex-col gap-1 py-2 text-sd">
              {destino === 'orden' && t.orden ? (
                <Link to="/personal/ordenes/$id" params={{ id: t.orden.id }} className={enlace}>Abrir orden de {t.folio}</Link>
              ) : <Link to="/personal/bandeja/$folio" params={{ folio: t.folio }} className={enlace}>{t.folio}</Link>}
              <span className="wrap-anywhere text-muted-foreground">{TIPOS_TRAMITE[t.tipo] ?? t.tipo} · {t.titular}</span>
              {destino === 'orden' && t.orden?.oposicion_hasta && <p>Espera el plazo de oposición, hasta el {formatoDia(t.orden.oposicion_hasta)}</p>}
              {mostrarMotivo && <p className="wrap-anywhere">{t.devolucion}</p>}
              {mostrarPlazo && <p>Fecha límite: {formatoDia(t.fecha_limite)}{t.dias_habiles != null && ` · ${textoPlazo(t.dias_habiles)}`}</p>}
            </li>
          ))}
        </ul>
      ) : vacio && <p className="text-sd text-muted-foreground">{vacio}</p>}
      {children}
    </Panel>
  )
}
