import { CircleAlert } from 'lucide-react'

import { Alert, AlertDescription } from '@/components/ui/alert'
import { cn } from '@/lib/utils'

export function ErrorFormulario({ mensaje, className }: { mensaje?: string; className?: string }) {
  return (
    <div className={cn('min-h-16', className)}>
      {mensaje && (
        <Alert variant="destructive" role="alert">
          <CircleAlert aria-hidden />
          <AlertDescription>{mensaje}</AlertDescription>
        </Alert>
      )}
    </div>
  )
}
