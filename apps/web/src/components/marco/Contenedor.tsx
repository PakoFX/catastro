import type { ComponentProps } from 'react'

import { cn } from '@/lib/utils'

/**
 * #197: el ancho y los márgenes laterales del portal, iguales en el encabezado, el pie y cada pantalla: hasta 1800 px
 * centrados (guía visual), con el mismo margen en cada tamaño.
 */
export function Contenedor({ className, ...props }: ComponentProps<'div'>) {
  return <div className={cn('mx-auto w-full max-w-[1800px] px-5 sm:px-8 lg:px-12 2xl:px-16', className)} {...props} />
}
