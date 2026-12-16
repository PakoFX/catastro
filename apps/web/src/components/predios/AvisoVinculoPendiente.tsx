import { Link } from '@tanstack/react-router'
import { Clock3 } from 'lucide-react'

import { useSolicitudesVinculacion } from '@/lib/api/endpoints/predios/predios'

/** #1135: el predio que espera la revisión del Gestor (RF-VIN-05) no sale en la lista; aquí se dice por qué. */
export function AvisoVinculoPendiente() {
  const solicitudes = useSolicitudesVinculacion({ estado: 'pendiente' })
  if (!solicitudes.data?.data.length) return null
  return (
    <p role="status" className="flex items-start gap-2 rounded-2xl border border-border bg-card p-5 text-b1">
      <Clock3 className="mt-0.5 size-5 shrink-0 text-primary" aria-hidden />
      <span className="min-w-0">
        Tienes un predio que aún no está a tu nombre: podrás hacer trámites cuando el Gestor apruebe el vínculo.{' '}
        <Link to="/mis-predios/vincular" className="font-semibold text-primary underline underline-offset-4">Ver la solicitud</Link>
      </span>
    </p>
  )
}
