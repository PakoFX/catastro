import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

/**
 * #649: en teléfono es solo el ícono (un círculo de 48 px), para tapar lo menos posible; el texto queda para el
 * lector de pantalla. Desde 640 px lleva la palabra «Ayuda».
 */
export function BotonAyuda({ flotante = false }: { flotante?: boolean }) {
  const enAyuda = useMatch({ from: '/_publico/ayuda', shouldThrow: false })
  if (enAyuda) return null

  return (
    <Button asChild className={cn('rounded-full shadow-md max-sm:size-12 max-sm:p-0 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring',
      flotante && 'fixed right-4 bottom-4 z-20 sm:right-6 sm:bottom-6')}>
      <Link to="/ayuda"><CircleHelp aria-hidden /><span className="max-sm:sr-only">Ayuda</span></Link>
    </Button>
  )
}
