import { ArrowLeft } from 'lucide-react'
import type { ComponentProps } from 'react'
import { createLink, useCanGoBack, useRouter } from '@tanstack/react-router'

import { cn } from '@/lib/utils'

export const EnlaceRegreso = createLink(function Enlace({
  children,
  className,
  onClick,
  textoRegreso = 'Regresar',
  usarHistorial = true,
  ...props
}: ComponentProps<'a'> & {
  /** Lo que dice cuando regresa con el historial; sin él, «Regresar». */
  textoRegreso?: string
  /** En false va siempre a `to`, aunque haya historial (p. ej. «Regresar al trámite»). */
  usarHistorial?: boolean
}) {
  const { history } = useRouter()
  const puedeRegresar = useCanGoBack() && usarHistorial

  return (
    <a
      {...props}
      className={cn('inline-flex w-fit items-center gap-1 text-sd font-semibold text-primary hover:underline', className)}
      onClick={(evento) => {
        const abreEnOtroContexto = evento.ctrlKey || evento.metaKey || evento.shiftKey || evento.altKey ||
          (props.target && props.target !== '_self')
        if (puedeRegresar && props.href && !evento.defaultPrevented && evento.button === 0 && !abreEnOtroContexto) {
          evento.preventDefault()
          history.back()
          return
        }
        onClick?.(evento)
      }}
    >
      <ArrowLeft className="size-4" aria-hidden />
      {puedeRegresar ? textoRegreso : children}
    </a>
  )
})

/**
 * #1128: «Cancelar» de un formulario hace lo mismo que el enlace de regreso: vuelve a la página anterior; abierto
 * directo, hace `abiertoDirecto`.
 */
export function useRegresar() {
  const router = useRouter()
  const puedeRegresar = useCanGoBack()
  return (abiertoDirecto: () => void) => (puedeRegresar ? router.history.back() : abiertoDirecto())
}
