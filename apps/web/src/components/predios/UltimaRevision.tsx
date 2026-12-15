import type { SolicitudPorNombreOutput } from '@/lib/api/modelos'

function estadoDe(s: SolicitudPorNombreOutput) {
  const predio = s.termina_en ? `el predio que termina en ${s.termina_en}` : 'el predio'
  if (s.estado === 'pendiente') return `Un Gestor está revisando ${predio}.`
  if (s.estado === 'aprobada') return `El Gestor aprobó ${predio}: ya está en tus predios.`
  return `El Gestor rechazó ${predio}: ${s.motivo ?? 'sin motivo'}`
}

/** RF-VIN-05 (EVE-8): en qué va la última revisión que pidió la cuenta. El `status` existe siempre para que se anuncie. */
export function UltimaRevision({ solicitud }: { solicitud: SolicitudPorNombreOutput | undefined }) {
  return (
    <div role="status" className="text-b1 empty:hidden">
      {solicitud && (
        <div className="flex flex-col gap-1 border-t pt-4">
          <p className="font-semibold">Tu última solicitud de revisión</p>
          <p className="wrap-anywhere text-muted-foreground">{estadoDe(solicitud)}</p>
        </div>
      )}
    </div>
  )
}
