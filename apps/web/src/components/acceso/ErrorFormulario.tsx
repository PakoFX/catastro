import { CircleAlert } from 'lucide-react'

import { Alert, AlertDescription } from '@/components/ui/alert'
import { cn } from '@/lib/utils'

/**
 * Aviso de error de todo el formulario. En una página reserva su alto para que nada brinque cuando aparece. En un
 * diálogo (`enDialogo`) va justo arriba de los botones y no reserva nada: el hueco vacío se veía entre los campos
 * (#1052) y, si aparece el error, solo bajan los botones, que son lo último.
 */
export function ErrorFormulario({ mensaje, className, enDialogo = false }: { mensaje?: string; className?: string; enDialogo?: boolean }) {
  if (enDialogo && !mensaje) return null
  return (
    <div className={cn(!enDialogo && 'min-h-16', className)}>
      {mensaje && (
        <Alert variant="destructive" role="alert">
          <CircleAlert aria-hidden />
          <AlertDescription>{mensaje}</AlertDescription>
        </Alert>
      )}
    </div>
  )
}
