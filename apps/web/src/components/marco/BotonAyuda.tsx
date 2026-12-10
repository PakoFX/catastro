import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function BotonAyuda({ className, compacto = false }: { className?: string; compacto?: boolean }) {
  const enAyuda = useMatch({ from: '/_publico/ayuda', shouldThrow: false })
  if (enAyuda) return null

  return (
    <Button asChild size={compacto ? 'icon' : 'default'}
      className={cn('rounded-full shadow-md', compacto && 'size-11 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring', className)}>
      <Link to="/ayuda" title={compacto ? 'Ayuda' : undefined}>
        <CircleHelp aria-hidden />
        <span className={compacto ? 'sr-only' : undefined}>Ayuda</span>
      </Link>
    </Button>
  )
}
