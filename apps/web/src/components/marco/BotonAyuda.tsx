import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

/**
 * #649: en teléfono es solo el ícono (un círculo de 48 px), para tapar lo menos posible; el texto queda para el
 * lector de pantalla. Desde 640 px lleva la palabra «Ayuda».
 * #686: en el backoffice lleva a la Ayuda del personal, sin salir de él, y es el círculo en todos los anchos: a 1280 px
 * la palabra tapaba texto de los paneles.
 */
export function BotonAyuda({ flotante = false }: { flotante?: boolean }) {
  const enAyuda = useMatch({ from: '/_publico/ayuda', shouldThrow: false })
  const enAyudaPersonal = useMatch({ from: '/personal/ayuda', shouldThrow: false })
  const personal = useMatch({ from: '/personal', shouldThrow: false })
  if (enAyuda || enAyudaPersonal) return null

  return (
    <Button asChild title={personal ? 'Ayuda' : undefined} className={cn('rounded-full shadow-md focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring',
      personal ? 'size-12 p-0' : 'max-sm:size-12 max-sm:p-0',
      flotante && 'fixed right-4 bottom-4 z-20 sm:right-6 sm:bottom-6')}>
      <Link to={personal ? '/personal/ayuda' : '/ayuda'}>
        <CircleHelp aria-hidden />
        <span className={personal ? 'sr-only' : 'max-sm:sr-only'}>Ayuda</span>
      </Link>
    </Button>
  )
}
