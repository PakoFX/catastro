import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { X } from 'lucide-react'

import { FiltroUsuario } from '@/components/bitacora/FiltroUsuario'
import { Chip } from '@/components/datos/Chip'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import {
  getDetalleUsuarioQueryOptions,
  getPrediosDeUsuarioQueryOptions,
  getTramitesDeUsuarioEnPredioQueryOptions,
} from '@/lib/api/endpoints/administracion/administracion'
import type { PasoTramiteOutput, TramiteDeCuentaOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDireccion, formatoFecha, formatoPesos } from '@/lib/formato'
import { ESTADOS_DOCUMENTO, ESTADOS_TRAMITE, TIPOS_TRAMITE } from '@/lib/tramites'
import { cn } from '@/lib/utils'

const RELACION: Record<string, string> = { titular: 'Titular', copropietario: 'Copropietario', vinculado: 'Vinculado' }
const DOCUMENTO_EMITIDO: Record<string, string> = { cedula: 'Cédula catastral', no_adeudo: 'Constancia de no adeudo' }

/** Los predios de la cuenta elegida, para que el Administrador los vea en el mapa (#915). */
export function PrediosDeUsuario({
  usuario,
  predio,
  onUsuario,
  onPredio,
}: {
  usuario?: number
  predio?: string
  onUsuario: (id?: number) => void
  onPredio: (uuid: string) => void
}) {
  const detalle = useQuery({ ...getDetalleUsuarioQueryOptions(usuario ?? 0), enabled: !!usuario, retry: false })
  const predios = useQuery({ ...getPrediosDeUsuarioQueryOptions(usuario ?? 0), enabled: !!usuario, retry: false })
  const lista = predios.data?.data.predios ?? []
  const cuenta = detalle.data?.data.usuario

  if (!usuario) {
    return (
      <div className="grid gap-1">
        <FiltroUsuario onCambiar={onUsuario} />
        <p className="text-sd text-muted-foreground">Elige un usuario para ver sus predios y lo que ha pedido de cada uno.</p>
      </div>
    )
  }
  return (
    <section aria-labelledby="titulo-predios-usuario" className="grid gap-2 rounded-md border border-border bg-card p-3 shadow-xs">
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <h2 id="titulo-predios-usuario" className="text-b1 font-semibold">
            Predios de {cuenta?.nombre ?? `usuario #${usuario}`}
          </h2>
          {cuenta && <p className="truncate text-sd text-muted-foreground">{cuenta.correo}</p>}
        </div>
        <Button type="button" variant="ghost" size="sm" onClick={() => onUsuario(undefined)}>
          <X aria-hidden />
          Cambiar usuario
        </Button>
      </div>
      {predios.isError ? (
        <ErrorConsulta consulta={predios} />
      ) : predios.isPending ? (
        <div role="status" className="grid gap-2">
          <span className="text-sd text-muted-foreground">Cargando sus predios…</span>
          <Skeleton className="h-12 w-full" />
        </div>
      ) : lista.length === 0 ? (
        <p role="status" className="text-sd text-muted-foreground">
          Este usuario no tiene predios registrados.
        </p>
      ) : (
        <ul className="flex flex-col gap-1.5" aria-label="Predios del usuario">
          {lista.map((p) => (
            <li key={p.uuid}>
              <button
                type="button"
                aria-current={p.uuid === predio || undefined}
                onClick={() => onPredio(p.uuid)}
                className={cn(
                  'flex w-full flex-col gap-0.5 rounded-sm border p-2 text-left text-sd transition-colors hover:bg-secondary/70 focus-visible:outline-2 focus-visible:outline-ring',
                  p.uuid === predio ? 'border-primary bg-secondary/70' : 'border-transparent',
                )}
              >
                <span className="font-semibold text-foreground">{p.clave ? formatoClave(p.clave) : 'Sin clave catastral'}</span>
                <span className="truncate text-muted-foreground">{formatoDireccion(p, { separador: ' · ' })}</span>
                <span className="text-sd font-medium text-primary">
                  {RELACION[p.relacion] ?? p.relacion}
                  {p.porcentaje && p.relacion !== 'titular' ? ` · ${p.porcentaje} %` : ''}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

/**
 * Todo lo que la cuenta pidió sobre el predio (#915): los casos abiertos arriba y, de cada trámite, cuándo lo pidió,
 * cuándo se le pidió pagar y cuánto, cuándo pagó y con qué, y cuándo se le entregó el documento.
 */
export function ActividadDeUsuarioEnPredio({ usuario, predio }: { usuario: number; predio: string }) {
  const actividad = useQuery({ ...getTramitesDeUsuarioEnPredioQueryOptions(usuario, predio), retry: false })
  if (actividad.isError) return <ErrorConsulta consulta={actividad} />
  if (actividad.isPending) {
    return (
      <div role="status" className="grid gap-2">
        <span className="text-sd text-muted-foreground">Cargando lo que pidió…</span>
        <Skeleton className="h-24 w-full" />
      </div>
    )
  }
  const { tramites, total_pagado } = actividad.data.data
  const abiertos = tramites.filter((t) => t.abierto)
  const cerrados = tramites.filter((t) => !t.abierto)
  return (
    <section aria-labelledby="titulo-actividad" className="grid gap-3">
      <div className="flex items-baseline justify-between gap-2">
        <h2 id="titulo-actividad" className="text-b1 font-semibold">
          Lo que pidió de este predio
        </h2>
        <span className="text-sd">
          Total pagado: <span className="font-semibold">{formatoPesos(total_pagado)}</span>
        </span>
      </div>
      {tramites.length === 0 ? (
        <p role="status" className="text-sd text-muted-foreground">
          No ha pedido ningún trámite de este predio.
        </p>
      ) : (
        <>
          <Grupo titulo={`Casos abiertos (${abiertos.length})`} tramites={abiertos} vacio="No tiene casos abiertos de este predio." />
          {cerrados.length > 0 && <Grupo titulo={`Terminados (${cerrados.length})`} tramites={cerrados} />}
        </>
      )}
    </section>
  )
}

function Grupo({ titulo, tramites, vacio }: { titulo: string; tramites: TramiteDeCuentaOutput[]; vacio?: string }) {
  return (
    <div className="grid gap-2">
      <h3 className="text-xs font-semibold tracking-wider text-muted-foreground uppercase">{titulo}</h3>
      {tramites.length === 0 ? (
        <p className="text-sd text-muted-foreground">{vacio}</p>
      ) : (
        <ul className="grid gap-2">
          {tramites.map((t) => (
            <li key={t.folio}>
              <Tramite tramite={t} />
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function Tramite({ tramite: t }: { tramite: TramiteDeCuentaOutput }) {
  const estado = ESTADOS_TRAMITE[t.estado]
  return (
    <article className="grid gap-2 rounded-md border border-border bg-card p-3 text-sd shadow-xs">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div className="min-w-0">
          <Link to="/personal/bandeja/$folio" params={{ folio: t.folio }} className="font-semibold text-primary underline-offset-2 hover:underline">
            {t.folio}
          </Link>
          <p className="text-muted-foreground">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</p>
        </div>
        <Chip tono={estado?.tono ?? 'neutro'}>{estado?.etiqueta ?? t.estado}</Chip>
      </header>
      {t.abierto && (
        <p>
          {t.gestor ? `Lo lleva ${t.gestor}` : 'Sin Gestor asignado todavía'}
          {t.dias_habiles != null &&
            (t.dias_habiles < 0
              ? ` · vencido hace ${-t.dias_habiles} días hábiles`
              : ` · le quedan ${t.dias_habiles} días hábiles (vence el ${formatoFecha(t.fecha_limite)})`)}
        </p>
      )}
      <ol className="grid gap-1 border-l-2 border-border pl-3" aria-label={`Línea de tiempo de ${t.folio}`}>
        {t.linea.map((p, i) => (
          <li key={i} className="grid">
            <span className="text-xs text-muted-foreground">{formatoFecha(p.cuando)}</span>
            <span>{textoPaso(p)}</span>
          </li>
        ))}
      </ol>
      {t.documentos.length > 0 && (
        <details>
          <summary className="cursor-pointer font-medium">Documentos que entregó ({t.documentos.length})</summary>
          <ul className="mt-1 grid gap-1">
            {t.documentos.map((d) => (
              <li key={d.nombre} className="flex flex-wrap items-center gap-2">
                <span>{d.nombre}</span>
                <Chip tono={ESTADOS_DOCUMENTO[d.estado]?.tono ?? 'neutro'}>{ESTADOS_DOCUMENTO[d.estado]?.etiqueta ?? d.estado}</Chip>
                {d.motivo && <span className="text-muted-foreground">Motivo: {d.motivo}</span>}
              </li>
            ))}
          </ul>
        </details>
      )}
      <p className="text-right">
        Pagado en este trámite: <span className="font-semibold">{formatoPesos(t.total_pagado)}</span>
      </p>
    </article>
  )
}

/** Una frase por momento de la línea de tiempo. */
export function textoPaso(p: PasoTramiteOutput): string {
  const detalle = p.detalle ? ` · ${p.detalle}` : ''
  switch (p.tipo) {
    case 'solicitud':
      return 'Lo solicitó'
    case 'estado':
      return `Pasó a «${ESTADOS_TRAMITE[p.estado ?? '']?.etiqueta ?? p.estado}»${detalle}`
    case 'orden':
      return `Se le pidió pagar ${p.monto ? formatoPesos(p.monto) : ''}${detalle}`
    case 'pago':
      return `Pagó ${p.monto ? formatoPesos(p.monto) : ''}${p.medio ? ` con ${p.medio}` : ''}${p.folio ? ` · recibo ${p.folio}` : ''}`
    case 'devolucion':
      return `Se le devolvió ${p.monto ? formatoPesos(p.monto) : ''}`
    case 'documento':
      return `Se le entregó ${DOCUMENTO_EMITIDO[p.detalle ?? ''] ?? 'el documento'}${p.folio ? ` con folio ${p.folio}` : ''}${p.estado === 'cancelado' ? ' (cancelado después)' : ''}`
    default:
      return p.tipo
  }
}
