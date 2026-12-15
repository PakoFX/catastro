import { cva, type VariantProps } from 'class-variance-authority'
import type { ComponentProps } from 'react'

import { cn } from '@/lib/utils'

// El ancho habitual se conserva como mínimo cuando hay espacio.
const chip = cva(
  'inline-flex max-w-full items-center justify-center whitespace-normal wrap-anywhere py-0.5 rounded-full border border-current px-3 text-center',
  {
    variants: {
      tono: {
        exito: 'bg-success-bg text-success-fg',
        aviso: 'bg-warning-bg text-warning-fg',
        error: 'bg-error-bg text-error-fg',
        info: 'bg-info-bg text-info-fg',
        neutro: 'bg-muted text-muted-foreground',
      },
      tamano: { normal: 'min-h-[26px] min-w-[min(100%,10.5rem)] text-sd', chico: 'min-h-[22px] min-w-[min(100%,7rem)] text-xs' },
    },
    defaultVariants: { tono: 'neutro', tamano: 'normal' },
  },
)

export function Chip({ className, tono, tamano, ...props }: ComponentProps<'span'> & VariantProps<typeof chip>) {
  return <span className={cn(chip({ tono, tamano }), className)} {...props} />
}
