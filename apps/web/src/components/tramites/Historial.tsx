import { useState, type ReactNode } from 'react'

import { Button } from '@/components/ui/button'

import type { EventoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'
import { estadoTramite } from '@/lib/tramites'

/** Un paso de la línea del tiempo: qué pasó, cuándo, quién (si se sabe) y por qué. */
export interface PasoHistorial {
  clave: string
  titulo: ReactNode
  fecha: string
  quien: string | null
  motivo?: string | null
}

/** Con más pasos que esto, la línea del tiempo muestra solo los más recientes hasta que se pide ver todo. */
export const PASOS_VISIBLES = 5

/**
 * Línea de tiempo del más viejo al más nuevo. El último punto va relleno. Si es larga, se ven los
 * `PASOS_VISIBLES` más recientes y un botón arriba despliega los anteriores.
 */
export function LineaTiempo({ pasos }: { pasos: PasoHistorial[] }) {
  const [todos, setTodos] = useState(false)
  const ocultos = todos || pasos.length <= PASOS_VISIBLES + 1 ? 0 : pasos.length - PASOS_VISIBLES
  const visibles = pasos.slice(ocultos)
  return (
    <div className="flex flex-col gap-3">
      {pasos.length > PASOS_VISIBLES + 1 && (
        // #1044: en una tarjeta angosta el texto pasa a dos renglones en vez de salirse.
        <Button type="button" variant="outline" size="sm" className="h-auto min-h-8 max-w-full self-start py-1 text-left whitespace-normal" aria-expanded={todos} onClick={() => setTodos(!todos)}>
          {todos ? 'Ver solo los más recientes' : `Ver los ${ocultos} pasos anteriores`}
        </Button>
      )}
      <ol className="flex flex-col">
        {visibles.map((p, i) => (
          <li key={p.clave} className="relative flex gap-4 pb-5 last:pb-0">
            {i < visibles.length - 1 && <span aria-hidden className="absolute left-[7px] top-5 h-full w-0.5 bg-border" />}
            <span
              aria-hidden
              className="relative mt-1 size-4 shrink-0 rounded-full border-2 border-primary bg-background data-[ultimo=true]:bg-primary"
              data-ultimo={i === visibles.length - 1}
            />
            <div className="min-w-0">
              <p className="wrap-anywhere text-b1 font-semibold">{p.titulo}</p>
              <p className="text-sd text-muted-foreground">{formatoFecha(p.fecha)}</p>
              {/* #1070: sin dato no se pinta una línea «—» vacía. */}
              {p.quien && <p className="text-sd text-muted-foreground">{`por ${p.quien}`}</p>}
              {p.motivo && <p className="mt-1 whitespace-pre-line wrap-anywhere text-sd">{p.motivo}</p>}
            </div>
          </li>
        ))}
      </ol>
    </div>
  )
}

/**
 * #1070: junta varias listas de pasos, ya ordenadas cada una, del más viejo al más nuevo. Lo que se guardó en la misma
 * operación tiene la misma hora exacta; entonces manda el orden de las listas (la causa antes que su efecto, p. ej. el
 * documento aprobado antes de «Por pagar») y, dentro de cada una, el orden en que llegaron.
 */
export function ordenarPasos(listas: PasoHistorial[][]): PasoHistorial[] {
  return listas
    .flatMap((pasos, lista) => pasos.map((paso, i) => ({ paso, lista, i, en: Date.parse(paso.fecha) })))
    .sort((a, b) => a.en - b.en || a.lista - b.lista || a.i - b.i)
    .map(({ paso }) => paso)
}

export const pasosDeEventos = (eventos: EventoTramiteOutput[]): PasoHistorial[] =>
  eventos.map((e, i) => ({ clave: `e-${e.creado_en}-${i}`, titulo: estadoTramite(e.a).etiqueta, fecha: e.creado_en, quien: e.quien ?? null, motivo: e.motivo }))

// Un Director que regresa el caso al Gestor es trabajo interno: el ciudadano no hizo nada ni tiene que hacer nada.
const devolucionInterna = (e: EventoTramiteOutput) => e.de === 'por_autorizar' && (e.a === 'pagado' || e.a === 'en_revision')
// El trámite pasa solo a revisión cuando el ciudadano envía sus documentos: «En revisión por ti» haría creer que él revisa.
const sinAutor = (e: EventoTramiteOutput) => e.a === 'en_revision' && e.quien === 'Solicitante'
// Solo estos pasos le dicen al ciudadano por qué; los demás motivos son notas del personal.
const CON_MOTIVO = ['observaciones', 'rechazado', 'cancelado', 'vencido']

/**
 * #994: los pasos que le importan al ciudadano. Sin devoluciones internas del Director, sin repetir el mismo estado
 * seguido, con el motivo solo cuando le toca corregir algo o el trámite terminó sin documento, y «Tú» en vez de
 * «Solicitante».
 */
export function pasosCiudadano(eventos: EventoTramiteOutput[]): PasoHistorial[] {
  const pasos: PasoHistorial[] = []
  let anterior: string | undefined
  eventos.forEach((e, i) => {
    if (devolucionInterna(e) || e.a === anterior) return
    anterior = e.a
    pasos.push({
      clave: `e-${e.creado_en}-${i}`,
      titulo: estadoTramite(e.a).etiqueta,
      fecha: e.creado_en,
      quien: sinAutor(e) ? null : e.quien === 'Solicitante' ? 'ti' : (e.quien ?? null),
      motivo: CON_MOTIVO.includes(e.a) ? e.motivo : null,
    })
  })
  return pasos
}

/**
 * #994: el historial del ciudadano: solo los estados de su trámite, en lenguaje claro (`pasosCiudadano`). El del
 * personal, con los movimientos del caso y las revisiones de documentos, es `HistorialConCaso`.
 */
export function Historial({ eventos }: { eventos: EventoTramiteOutput[] }) {
  return <LineaTiempo pasos={pasosCiudadano(eventos)} />
}
