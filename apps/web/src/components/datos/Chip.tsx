import { cva, type VariantProps } from 'class-variance-authority'
import type { ComponentProps } from 'react'

import { cn } from '@/lib/utils'

// Ancho FIJO (prototipo cat-chip): todos los chips de una columna miden igual.
const chip = cva(
  'inline-flex shrink-0 items-center justify-center truncate rounded-full border border-current px-3 text-center',
  {
    variants: {
      tono: {
        exito: 'bg-success-bg text-success-fg',
        aviso: 'bg-warning-bg text-warning-fg',
        error: 'bg-error-bg text-error-fg',
        info: 'bg-info-bg text-info-fg',
        neutro: 'bg-muted text-muted-foreground',
      },
      tamano: { normal: 'h-[26px] w-42 text-sd', chico: 'h-[22px] w-28 text-xs' },
    },
    defaultVariants: { tono: 'neutro', tamano: 'normal' },
  },
)

export function Chip({ className, tono, tamano, ...props }: ComponentProps<'span'> & VariantProps<typeof chip>) {
  return <span className={cn(chip({ tono, tamano }), className)} {...props} />
}
