import { cva, type VariantProps } from 'class-variance-authority'
import type { ComponentProps } from 'react'

import { cn } from '@/lib/utils'

// El ancho habitual se conserva cuando hay espacio.
const chip = cva(
  'inline-flex max-w-full shrink-0 items-center justify-center whitespace-normal wrap-anywhere py-0.5 rounded-full border border-current px-3 text-center',
  {
    variants: {
      tono: {
        exito: 'bg-success-bg text-success-fg',
        aviso: 'bg-warning-bg text-warning-fg',
        error: 'bg-error-bg text-error-fg',
        info: 'bg-info-bg text-info-fg',
        neutro: 'bg-muted text-muted-foreground',
        // #1069: rellenos con el color fuerte, para distinguir dos estados del mismo tono (p. ej. Emitido de Pagado).
        'exito-fuerte': 'border-transparent bg-success-fg font-semibold text-success-bg',
        'aviso-fuerte': 'border-transparent bg-warning-fg font-semibold text-warning-bg',
        'info-fuerte': 'border-transparent bg-info-fg font-semibold text-info-bg',
        // Terminado sin resultado (vencido, cancelado): borde punteado y sin fondo.
        cerrado: 'border-dashed bg-transparent text-muted-foreground',
      },
      tamano: { normal: 'min-h-[26px] w-42 text-sd', chico: 'min-h-[22px] w-28 text-xs' },
    },
    defaultVariants: { tono: 'neutro', tamano: 'normal' },
  },
)

export function Chip({ className, tono, tamano, ...props }: ComponentProps<'span'> & VariantProps<typeof chip>) {
  return <span className={cn(chip({ tono, tamano }), className)} {...props} />
}
