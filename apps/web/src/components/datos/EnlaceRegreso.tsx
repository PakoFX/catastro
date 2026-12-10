import { ArrowLeft } from 'lucide-react'
import type { ComponentProps } from 'react'
import { createLink, useCanGoBack, useRouter } from '@tanstack/react-router'

import { cn } from '@/lib/utils'

export const EnlaceRegreso = createLink(function Enlace({
  children,
  className,
  onClick,
  ...props
}: ComponentProps<'a'>) {
  const { history } = useRouter()
  const puedeRegresar = useCanGoBack()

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
      {puedeRegresar ? 'Regresar' : children}
    </a>
  )
})
