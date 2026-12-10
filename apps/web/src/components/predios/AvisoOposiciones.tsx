import { useQuery, useQueryClient } from '@tanstack/react-query'
import { TriangleAlert } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { getMisOposicionesQueryKey, getMisOposicionesQueryOptions, useOponerse } from '@/lib/api/endpoints/ordenes/ordenes'
import { formatoClave, formatoDia } from '@/lib/formato'

/** RF-MOV-02 (EVE-9): alguien pidió poner a su nombre un predio tuyo o uno colindante. Tienes un plazo para oponerte. */
export function AvisoOposiciones() {
  const queryClient = useQueryClient()
  const lista = useQuery(getMisOposicionesQueryOptions()).data?.data
  const oponerse = useOponerse()
  if (!lista?.length) return null
  return (
    <div className="flex flex-col gap-3">
      {lista.map((o) => (
        <Alert key={o.folio} variant={o.opuesta ? 'default' : 'destructive'}>
          <TriangleAlert aria-hidden />
          <AlertTitle>Cambio de propietario pedido sobre tu predio o uno colindante</AlertTitle>
          <AlertDescription className="flex flex-col gap-2">
            <p>
              {o.comprador} pidió poner a su nombre el predio <span className="font-mono">{formatoClave(o.clave)}</span> (trámite{' '}
              <span className="font-mono">{o.folio}</span>).{' '}
              {o.opuesta
                ? 'Ya hay una oposición registrada; el Director resolverá.'
                : `Si no lo vendiste o el cambio te afecta, oponte a más tardar el ${formatoDia(o.plazo)}.`}
            </p>
            {!o.opuesta && (
              <DialogoMotivo
                disparador={
                  <Button size="sm" variant="outline" className="self-start">
                    Oponerme
                  </Button>
                }
                titulo="Oponerte al cambio de propietario"
                descripcion="El predio queda en controversia y el Director decide con lo que escribas aquí y el expediente del comprador."
                confirmar="Oponerme"
                minimo={10}
                accion={async (motivo) => {
                  await oponerse.mutateAsync({ folio: o.folio, data: { motivo } })
                  await queryClient.invalidateQueries({ queryKey: getMisOposicionesQueryKey() })
                  toast.success('Oposición registrada')
                }}
              />
            )}
          </AlertDescription>
        </Alert>
      ))}
    </div>
  )
}
