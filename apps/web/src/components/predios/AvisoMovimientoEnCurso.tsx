import { Link } from '@tanstack/react-router'
import { Clock3 } from 'lucide-react'

import type { MiPredioOutput } from '@/lib/api/modelos'
import { cn } from '@/lib/utils'

const MOVIMIENTOS: Record<NonNullable<MiPredioOutput['movimiento_tipo']>, string> = {
  alta: 'un alta',
  fusion: 'una fusión',
  subdivision: 'una subdivisión',
  baja: 'una baja',
  cambio_propietario: 'un cambio de propietario',
}

/**
 * #1072: por qué no se puede pedir algo mientras el predio tiene un movimiento en curso. Un solo aviso para todos los
 * trámites, visible desde el inicio junto al botón deshabilitado (que lo enlaza con `aria-describedby={id}`): qué
 * movimiento es, su folio con enlace a su detalle y qué hacer.
 */
export function AvisoMovimientoEnCurso({ id, folio, tipo, para, className }: {
  id?: string
  /** Sin folio: el cambio de propietario que pidió otra persona. */
  folio?: string | null
  tipo?: MiPredioOutput['movimiento_tipo']
  /** Lo que se podrá pedir: «la cédula catastral», «otro movimiento»… */
  para: string
  className?: string
}) {
  return (
    <p id={id} className={cn('flex items-start gap-2 text-b1', className)}>
      <Clock3 className="mt-0.5 size-5 shrink-0 text-primary" aria-hidden />
      <span className="min-w-0 wrap-anywhere">
        Este predio tiene {tipo ? MOVIMIENTOS[tipo] : 'un movimiento'} en curso
        {folio && <>: <Link to="/mis-tramites/$folio" params={{ folio }} className="font-semibold text-primary underline underline-offset-4">{folio}</Link></>}.
        {' '}Podrás pedir {para} cuando termine.
      </span>
    </p>
  )
}
