import { Lock } from 'lucide-react'
import type { ComponentProps } from 'react'

import { Input } from '@/components/ui/input'
import { cn } from '@/lib/utils'

/**
 * #1134: dato que se muestra en un formulario y no se puede cambiar ahí. Fondo gris y candado, sin el anillo rojo de
 * los campos que se escriben; con el teclado se marca con un borde neutro, para no perder de vista dónde está el foco.
 */
export function EntradaFija({ className, ...props }: ComponentProps<'input'>) {
  return (
    <div className="relative min-w-0">
      <Input
        {...props}
        readOnly
        aria-readonly
        className={cn('cursor-default border-transparent bg-muted pe-11 focus-visible:border-muted-foreground focus-visible:ring-0', className)}
      />
      <Lock aria-hidden className="pointer-events-none absolute inset-y-0 end-3 my-auto size-5 text-muted-foreground" />
    </div>
  )
}
