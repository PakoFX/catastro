import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { useCancelar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { cn } from '@/lib/utils'

const hora = new Intl.DateTimeFormat('es-MX', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'America/Mexico_City' })

/** DIO-12: cancelar mientras la API lo permita, con su hora límite; si ya no se puede, dice por qué. */
export function CancelarTramite({ tramite: t, onCancelado }: { tramite: DetalleTramiteOutput; onCancelado: (t: DetalleTramiteOutput) => Promise<void> }) {
  const cancelar = useCancelar()
  const c = t.cancelacion
  if (!c?.puede && !c?.motivo) return null

  async function alCancelar() {
    const r = await cancelar.mutateAsync({ folio: t.folio })
    await onCancelado(r.data)
    toast.success(`Trámite ${t.folio} cancelado`)
  }

  return (
    // En revisión, el motivo sustituye el botón y su aviso de hora límite.
    <div role="status" className={cn('flex flex-col gap-2 text-sd', t.estado === 'en_revision' && 'min-h-24')}>
      {c.puede ? (
        <>
          <DialogoMotivo
            disparador={<Button variant="outline">Cancelar trámite</Button>}
            titulo={`Cancelar ${t.folio}`}
            descripcion="El trámite se cierra y no se puede reabrir; puedes iniciar otro después."
            confirmar="Cancelar trámite"
            accion={alCancelar}
          />
          {c.hasta && <p className="text-muted-foreground">Puedes cancelarlo hasta las {hora.format(new Date(c.hasta))}, si ningún Gestor lo toma antes.</p>}
        </>
      ) : (
        <p className="text-muted-foreground">{c.motivo}</p>
      )}
    </div>
  )
}
