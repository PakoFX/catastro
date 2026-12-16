import { Link } from '@tanstack/react-router'
import { Clock3 } from 'lucide-react'

import type { MiPredioOutput } from '@/lib/api/modelos'
import { cn } from '@/lib/utils'

const enlace = 'font-semibold text-primary underline underline-offset-4'

/**
 * #1135: el predio aún no está a nombre de la persona y no admite ningún trámite. Dice el motivo y qué hacer, con el
 * mismo aspecto que `AvisoMovimientoEnCurso` (#1072). La API responde lo mismo (409).
 */
export function AvisoSinTramites({ impedimento, folio, className }: {
  impedimento: NonNullable<MiPredioOutput['impedimento']>
  /** Folio del alta, si sigue abierta. */
  folio?: string | null
  className?: string
}) {
  return (
    <p className={cn('flex items-start gap-2 text-b1', className)}>
      <Clock3 className="mt-0.5 size-5 shrink-0 text-primary" aria-hidden />
      <span className="min-w-0 wrap-anywhere">
        {impedimento === 'alta' ? (
          <>
            Este predio aún no está a tu nombre: podrás hacer trámites cuando se autorice su alta
            {folio && <> (<Link to="/mis-tramites/$folio" params={{ folio }} className={enlace}>{folio}</Link>)</>}.
          </>
        ) : 'Este predio no tiene dueño en el padrón: acude a Catastro para regularizarlo y poder hacer trámites.'}
      </span>
    </p>
  )
}
