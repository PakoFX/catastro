import { cva, type VariantProps } from 'class-variance-authority'
import type { ComponentProps } from 'react'

import { cn } from '@/lib/utils'

/** Ancho de las pantallas del personal (KAT-12): `datos` para listas, tablas y tableros; `detalle` para un solo registro. */
const ancho = cva('mx-auto flex w-full min-w-0 flex-col gap-6', {
  variants: { tipo: { datos: 'max-w-[1800px]', detalle: 'max-w-[1800px]' } },
})

export function AnchoPagina({ tipo, className, ...props }: ComponentProps<'div'> & { tipo: NonNullable<VariantProps<typeof ancho>['tipo']> }) {
  return <div className={cn(ancho({ tipo }), className)} {...props} />
}
