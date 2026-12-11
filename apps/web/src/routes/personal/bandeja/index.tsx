import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones, FiltroTexto } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getBandejaQueryOptions, getGestoresActivosQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { curp, rfc } from '@/lib/esquemas/comunes'
import { consultaSesion } from '@/lib/sesion'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { ESTADOS_TRAMITE, TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'

const POR_PAGINA = 20
// MIG-4 (#239): CURP o RFC exactos del titular o de quien lo pidió.
const persona = z.union([curp, rfc], 'Escribe una CURP de 18 caracteres o un RFC de 12 o 13')

export const Route = createFileRoute('/personal/bandeja/')({
  validateSearch: z.object({
    pagina: z.coerce.number().int().min(1).optional().catch(undefined),
    estado: z.string().optional().catch(undefined),
    tipo: z.string().optional().catch(undefined),
    caso: z.enum(['libres', 'mios', 'devueltos']).optional().catch(undefined),
    gestor: z.coerce.number().int().positive().optional().catch(undefined),
    persona: persona.optional().catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['tramite:ver:todos']),
  head: () => ({ meta: [{ title: 'Bandeja de trámites · Backoffice Catastro' }] }),
  component: Bandeja,
})

// RF-CAS-01: alerta del plazo de 15 días hábiles. La API cuenta los días hábiles (sin fines de semana ni inhábiles).
const AVISO_DIAS_HABILES = 3

function plazo(dias: number) {
  if (dias < 0) return `Venció hace ${-dias} ${dias === -1 ? 'día hábil' : 'días hábiles'}`
  if (dias === 0) return 'Vence hoy'
  return dias === 1 ? 'Queda 1 día hábil' : `Quedan ${dias} días hábiles`
}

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
  const { pagina = 1, estado, tipo, caso, gestor, persona: deQuien } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(
    getBandejaQueryOptions({ pagina, por_pagina: POR_PAGINA, estado, tipo, caso, gestor, persona: deQuien }, { query: { placeholderData: (p) => p } }),
  )
  // RF-CAS-06: Dirección y Administración ven la carga de cada Gestor.
  const reasigna = (useQuery(consultaSesion()).data?.data.permisos ?? []).includes('caso:reasignar:todos')
  const gestores = useQuery({ ...getGestoresActivosQueryOptions(), enabled: reasigna }).data?.data ?? []
  const datos = lista.data?.data

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Bandeja de trámites" descripcion="Trámites abiertos, del más reciente al más viejo. Con filtro de estado se incluyen los cerrados." />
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
        <FiltroOpciones
          id="caso"
          etiqueta="Caso"
          valor={caso}
          opciones={[
            { valor: 'libres', etiqueta: 'Sin asignar' },
            { valor: 'mios', etiqueta: 'Míos' },
            { valor: 'devueltos', etiqueta: 'Devueltos por el Director' },
          ]}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, caso: v as 'libres' | 'mios' | 'devueltos' | undefined, pagina: 1 }) })}
        />
        {reasigna && (
          <FiltroOpciones
            id="gestor"
            etiqueta="Gestor"
            valor={gestor ? String(gestor) : undefined}
            opciones={gestores.map((g) => ({
              valor: String(g.id),
              etiqueta: `${g.nombre} · ${g.abiertos} ${g.abiertos === 1 ? 'caso abierto' : 'casos abiertos'}`,
            }))}
            onCambiar={(v) => navegar({ search: (s) => ({ ...s, gestor: v ? Number(v) : undefined, pagina: 1 }) })}
          />
        )}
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
        <Table movil="filas" aria-label="Bandeja de trámites">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Trámite</TableHead>
              <TableHead>Titular</TableHead>
              <TableHead>Predio</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Lo lleva</TableHead>
              <TableHead>Recibido</TableHead>
              <TableHead>Vence</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={7} />
            ) : lista.isError ? (
              <FilaMensaje columnas={7} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={7}>No hay trámites con estos filtros.</FilaMensaje>
            ) : (
              datos?.elementos.map((t) => {
                const e = pasoTramite(t)
                const dias = t.dias_habiles ?? null
                const urge = dias !== null && dias <= AVISO_DIAS_HABILES
                return (
                  <TableRow key={t.folio}>
                    <TableCell etiquetaMovil="Trámite">
                      <Link to="/personal/bandeja/$folio" params={{ folio: t.folio }} className="font-mono font-semibold text-primary underline">
                        {t.folio}
                      </Link>
                      <span className="block text-sd text-muted-foreground">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Titular">{t.titular}</TableCell>
                    <TableCell etiquetaMovil="Predio">
                      <span className="block">{t.direccion ?? '—'}</span>
                      <span className="font-mono text-sd text-muted-foreground">{formatoClave(t.clave)}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Estado">
                      <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
                      {t.devolucion && <span className="block text-sd text-muted-foreground">Devuelto por el Director: {t.devolucion}</span>}
                    </TableCell>
                    <TableCell etiquetaMovil="Lo lleva" className={t.asignado ? undefined : 'text-muted-foreground'}>{t.asignado ?? 'Sin asignar'}</TableCell>
                    <TableCell etiquetaMovil="Recibido">{formatoFecha(t.fecha_solicitud)}</TableCell>
                    <TableCell etiquetaMovil="Vence">
                      <span className={urge ? 'font-semibold text-destructive' : undefined}>{formatoDia(t.fecha_limite)}</span>
                      {dias !== null && (
                        <span className={`block text-sd ${urge ? 'font-semibold text-destructive' : 'text-muted-foreground'}`}>{plazo(dias)}</span>
                      )}
                    </TableCell>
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
