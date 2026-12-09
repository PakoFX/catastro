import { CircleAlert } from 'lucide-react'

import { Alert, AlertDescription } from '@/components/ui/alert'

export function ErrorFormulario({ mensaje }: { mensaje?: string }) {
  return (
    <div className="min-h-16">
      {mensaje && (
        <Alert variant="destructive" role="alert">
          <CircleAlert aria-hidden />
          <AlertDescription>{mensaje}</AlertDescription>
        </Alert>
      )}
    </div>
  )
}
