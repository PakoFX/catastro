import { useQueryClient } from '@tanstack/react-query'
import { UserRoundCog } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { getCasoTramiteQueryKey, useGestoresActivos, useReasignarCaso } from '@/lib/api/endpoints/tramites/tramites'
import { motivoCaso } from '@/lib/motivo'

/** RF-CAS-06 (ADR-0011): el Director o el Administrador asigna un caso libre o lo pasa a otro Gestor activo, con motivo; ve cuántos casos lleva cada uno. */
export function ReasignarCaso({ folio, onCambio }: { folio: string; onCambio: () => Promise<unknown> }) {
  const queryClient = useQueryClient()
  const gestores = useGestoresActivos({ folio }) // MIG-8: sin quien ya lo lleva ni quien lo pidió
  const reasignar = useReasignarCaso()
  const [gestor, setGestor] = useState('')
  const lista = gestores.data?.data ?? []
  const elegido = lista.find((g) => String(g.id) === gestor)

  return (
    <Panel titulo="Reasignar caso" className="@container min-w-0">
      <div className="flex flex-wrap items-end gap-3">
        <div className="grid min-w-0 flex-[1_1_14rem] gap-1.5">
          <Label htmlFor="reasignar-gestor">Gestor que lo recibe</Label>
          <Select value={gestor} onValueChange={setGestor} disabled={gestores.isPending}>
            <SelectTrigger id="reasignar-gestor" className="w-full min-w-0 *:data-[slot=select-value]:min-w-0">
              <SelectValue placeholder={gestores.isPending ? 'Cargando…' : 'Elige un Gestor'} />
            </SelectTrigger>
            <SelectContent>
              {lista.map((g) => (
                <SelectItem key={g.id} value={String(g.id)}>
                  {g.nombre} · {g.abiertos} {g.abiertos === 1 ? 'caso abierto' : 'casos abiertos'}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <DialogoMotivo
          disparador={
            <Button variant="outline" disabled={!elegido}>
              <UserRoundCog aria-hidden /> Reasignar
            </Button>
          }
          titulo={`Reasignar ${folio}`}
          descripcion={elegido ? `El caso pasa a ${elegido.nombre}. El motivo queda en el historial del caso y en la bitácora.` : ''}
          confirmar="Reasignar"
          variante="default"
          regla={motivoCaso}
          accion={async (motivo) => {
            await reasignar.mutateAsync({ folio, data: { gestor: Number(gestor), motivo } })
            await Promise.all([queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) }), gestores.refetch(), onCambio()])
            setGestor('')
            toast.success(`${folio} reasignado a ${elegido?.nombre ?? 'otro Gestor'}`)
          }}
        />
      </div>
    </Panel>
  )
}
