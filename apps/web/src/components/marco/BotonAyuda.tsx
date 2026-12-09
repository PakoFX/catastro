import { Link, useMatch } from '@tanstack/react-router'
import { CircleHelp } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function BotonAyuda({ className }: { className?: string }) {
  const enAyuda = useMatch({ from: '/_publico/ayuda', shouldThrow: false })
  if (enAyuda) return null

  return (
    <Button asChild className={cn('rounded-full shadow-md', className)}>
      <Link to="/ayuda"><CircleHelp aria-hidden /> Ayuda</Link>
    </Button>
  )
}
