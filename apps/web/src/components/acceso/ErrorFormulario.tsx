import { CircleAlert } from 'lucide-react'

import { Alert, AlertDescription } from '@/components/ui/alert'

/** Error general del formulario (`errors.root`). El espacio no se reserva: aparece tras enviar. */
export function ErrorFormulario({ mensaje }: { mensaje?: string }) {
  if (!mensaje) return null
  return (
    <Alert variant="destructive" role="alert">
      <CircleAlert aria-hidden />
      <AlertDescription>{mensaje}</AlertDescription>
    </Alert>
  )
}
