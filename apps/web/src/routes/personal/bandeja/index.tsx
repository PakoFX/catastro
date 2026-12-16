import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones, FiltroTexto } from '@/components/datos/Filtro'
import { SelectorOpciones } from '@/components/datos/SelectorOpciones'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { PestanasCaso } from '@/components/personal/PestanasCaso'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ChipPrioridad } from '@/components/tramites/ChipPrioridad'
import { interpretarError } from '@/lib/api/cliente'
import { getBandejaQueryOptions, getGestoresActivosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { curp, rfc } from '@/lib/esquemas/comunes'
import { consultaSesion } from '@/lib/sesion'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { AL_DIA, DIAS_AVISO_PLAZO, ESTADOS_TRAMITE, TIPOS_TRAMITE, estadoTramite, textoEspera, textoLleva, textoPlazo } from '@/lib/tramites'

const POR_PAGINA = 20
// MIG-4 (#239): CURP o RFC exactos del titular o de quien lo pidió.
const persona = z.union([curp, rfc], 'Escribe una CURP de 18 caracteres o un RFC de 12 o 13')

export const Route = createFileRoute('/personal/bandeja/')({
  validateSearch: z.object({
    pagina: z.coerce.number().int().min(1).optional().catch(undefined),
    estado: z.string().optional().catch(undefined),
    tipo: z.string().optional().catch(undefined),
    caso: z.enum(['libres', 'mios', 'devueltos', 'cobros']).optional().catch(undefined),
    gestor: z.coerce.number().int().positive().optional().catch(undefined),
    persona: persona.optional().catch(undefined),
    // #927: por omisión, por prioridad; «recientes», del más nuevo al más viejo.
    orden: z.enum(['prioridad', 'recientes']).optional().catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['tramite:ver:todos']),
  head: () => ({ meta: [{ title: 'Bandeja de trámites · Backoffice Catastro' }] }),
  component: Bandeja,
})

// RF-CAS-01: alerta del plazo de 15 días hábiles. La API cuenta los días hábiles (sin fines de semana ni inhábiles).
const AVISO_DIAS_HABILES = DIAS_AVISO_PLAZO
const plazo = textoPlazo

/**
 * MIG-11 (#310): en un movimiento con plano, el trámite queda «por autorizar» desde que se paga; el paso real lo dice
 * su orden de trabajo. Baja, cambio de propietario y de zona no se trazan: su «Por autorizar» es el real.
 */
function pasoTramite(t: { estado: string; tipo: string; orden?: { estado: string } | null }) {
  if (['pagado', 'por_autorizar'].includes(t.estado) && t.orden && ['alta', 'fusion', 'subdivision'].includes(t.tipo)) {
    if (['abierta', 'en_trazo'].includes(t.orden.estado)) return { etiqueta: 'Por trazar', tono: 'aviso' as const }
    if (t.orden.estado === 'por_autorizar') return { etiqueta: 'Plano por autorizar', tono: 'info' as const }
  }
  return estadoTramite(t.estado)
}

function Bandeja() {
  const { pagina = 1, estado, tipo, caso, gestor, persona: deQuien, orden } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(
    getBandejaQueryOptions({ pagina, por_pagina: POR_PAGINA, estado, tipo, caso, gestor, persona: deQuien, orden }, { query: { placeholderData: (p) => p, ...AL_DIA } }),
  )
  // RF-CAS-06: Dirección y Administración ven la carga de cada Gestor.
  const sesion = useQuery(consultaSesion()).data?.data
  const reasigna = (sesion?.permisos ?? []).includes('caso:reasignar:todos')
  const gestores = useQuery({ ...getGestoresActivosQueryOptions(), enabled: reasigna }).data?.data ?? []
  const datos = lista.data?.data

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Bandeja de trámites" descripcion="Trámites abiertos, del más reciente al más viejo. Con filtro de estado se incluyen los cerrados." />
      <PestanasCaso caso={caso} gestor={sesion?.rol === 'GES'} cobros={(sesion?.permisos ?? []).includes('cobro:autorizar:todos')} />
      <BarraFiltros>
        <FiltroOpciones
          id="estado"
          etiqueta="Estado"
          valor={estado}
          opciones={Object.entries(ESTADOS_TRAMITE).map(([valor, e]) => ({ valor, etiqueta: e.etiqueta }))}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, estado: v, pagina: 1 }) })}
        />
        <FiltroOpciones
          id="tipo"
          etiqueta="Trámite"
          valor={tipo}
          opciones={Object.entries(TIPOS_TRAMITE).map(([valor, etiqueta]) => ({ valor, etiqueta }))}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, tipo: v, pagina: 1 }) })}
        />
        {reasigna && (
          <SelectorOpciones
            id="gestor"
            todos="Todos"
            // #985: «nombre · N casos abiertos» se recorta con «…» dentro de su caja en vez de encimarse con «Ordenar por».
            triggerClassName="min-w-0 *:data-[slot=select-value]:block *:data-[slot=select-value]:min-w-0 *:data-[slot=select-value]:truncate"
            etiqueta="Gestor"
            valor={gestor ? String(gestor) : undefined}
            opciones={gestores.map((g) => ({
              valor: String(g.id),
              etiqueta: `${g.nombre} · ${g.abiertos} ${g.abiertos === 1 ? 'caso abierto' : 'casos abiertos'}`,
            }))}
            onCambiar={(v) => navegar({ search: (s) => ({ ...s, gestor: v ? Number(v) : undefined, pagina: 1 }) })}
            className="w-full sm:w-72"
          />
        )}
        <SelectorOpciones
          id="orden"
          etiqueta="Ordenar por"
          valor={orden === 'recientes' ? 'recientes' : undefined}
          todos="Prioridad"
          opciones={[{ valor: 'recientes', etiqueta: 'Más recientes' }]}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, orden: v === 'recientes' ? 'recientes' : undefined, pagina: 1 }) })}
          className="w-full sm:w-48"
        />
        <FiltroTexto
          etiqueta="CURP o RFC"
          valor={deQuien}
          placeholder="De quién es el trámite"
          onCambiar={(v) => {
            const r = v ? persona.safeParse(v) : undefined
            if (r && !r.success) return void toast.error(r.error.issues[0]?.message ?? 'CURP o RFC no válidos')
            void navegar({ search: (s) => ({ ...s, persona: r?.data, pagina: 1 }) })
          }}
        />
      </BarraFiltros>
      <MarcoTabla>
        {/* #685: cuatro columnas, con el plazo primero: a 1280 px, con el menú del personal, cabe todo sin desplazar. */}
        <Table movil="filas" aria-label="Bandeja de trámites">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Plazo</TableHead>
              <TableHead>Folio y trámite</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Lo lleva</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={4} />
            ) : lista.isError ? (
              <FilaMensaje columnas={4} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={4}>No hay trámites con estos filtros.</FilaMensaje>
            ) : (
              datos?.elementos.map((t) => {
                const e = pasoTramite(t)
                const dias = t.dias_habiles ?? null
                const urge = dias !== null && dias <= AVISO_DIAS_HABILES
                return (
                  <TableRow key={t.folio}>
                    <TableCell etiquetaMovil="Plazo">
                      {t.prioridad && t.prioridad !== 'normal' && <span className="mb-1 block"><ChipPrioridad prioridad={t.prioridad} /></span>}
                      <span className={`block ${urge ? 'font-semibold text-destructive' : ''}`}>{dias !== null ? plazo(dias) : 'Terminado'}</span>
                      <span className="block text-sd text-muted-foreground">Vence el {formatoDia(t.fecha_limite)}</span>
                      <span className="block text-sd text-muted-foreground">
                        Solicitado el {formatoFecha(t.fecha_solicitud)}{t.dias_transcurridos != null && ` · ${textoLleva(t.dias_transcurridos)}`}
                      </span>
                      {t.documento_esperando != null && <span className="block text-sd text-muted-foreground">{textoEspera(t.documento_esperando)}</span>}
                    </TableCell>
                    <TableCell etiquetaMovil="Folio y trámite" className="whitespace-normal">
                      <Link to="/personal/bandeja/$folio" params={{ folio: t.folio }} className="font-mono font-semibold text-primary underline">
                        {t.folio}
                      </Link>
                      <span className="block">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</span>
                      <span className="block text-sd text-muted-foreground">{t.titular}</span>
                      {t.direccion && <span className="block text-sd text-muted-foreground">{t.direccion}</span>}
                    </TableCell>
                    <TableCell etiquetaMovil="Estado" className="whitespace-normal">
                      <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
                      {t.devolucion && <span className="block max-w-80 text-sd text-muted-foreground">Devuelto por el Director: {t.devolucion}</span>}
                      {/* #858: el solicitante ya respondió al rechazo. */}
                      {!!t.corregidos && (
                        <span className="mt-1 block"><Chip tono="info" tamano="chico">{t.corregidos === 1 ? '1 documento corregido' : `${t.corregidos} documentos corregidos`}</Chip></span>
                      )}
                    </TableCell>
                    <TableCell etiquetaMovil="Lo lleva" className={t.asignado ? 'whitespace-normal' : 'whitespace-normal text-muted-foreground'}>{t.asignado ?? 'Sin asignar'}</TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
        <Paginacion
          pagina={pagina}
          porPagina={POR_PAGINA}
          total={datos?.total ?? 0}
          nombre="trámites"
          onCambiar={(p) => navegar({ search: (s) => ({ ...s, pagina: p }) })}
        />
      </MarcoTabla>
    </AnchoPagina>
  )
}
