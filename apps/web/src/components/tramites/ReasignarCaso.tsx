import { useQueryClient } from '@tanstack/react-query'
import { UserRoundCog } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { getBandejaQueryKey, getCasoTramiteQueryKey, getGestoresActivosQueryKey, useGestoresActivos, useReasignarCaso } from '@/lib/api/endpoints/tramites/tramites'
import { motivoCaso } from '@/lib/motivo'

/** RF-CAS-06 (ADR-0011): el Director o el Administrador asigna un caso libre o lo pasa a otro Gestor activo, con motivo; ve cuántos casos lleva cada uno. */
export function ReasignarCaso({ folio, asignado, onCambio }: { folio: string; asignado?: string | null; onCambio: () => Promise<unknown> }) {
  const queryClient = useQueryClient()
  const gestores = useGestoresActivos({ folio }) // MIG-8: sin quien ya lo lleva ni quien lo pidió
  const reasignar = useReasignarCaso()
  const [gestor, setGestor] = useState('')
  const lista = gestores.data?.data ?? []
  const elegido = lista.find((g) => String(g.id) === gestor)
  const accion = asignado ? 'Reasignar' : 'Asignar'

  return (
    <Panel titulo={`${accion} caso`} className="@container min-w-0">
      <div className="grid gap-3 @md:grid-cols-[minmax(0,1fr)_9rem] @md:items-end">
        <div className="grid min-w-0 gap-1.5">
          <Label htmlFor="reasignar-gestor">Gestor que lo recibe</Label>
          <Select value={gestor} onValueChange={setGestor} disabled={gestores.isPending}>
            <SelectTrigger id="reasignar-gestor" className="w-full min-w-0 *:data-[slot=select-value]:min-w-0">
              <SelectValue placeholder={gestores.isPending ? 'Cargando…' : 'Elige un Gestor'} />
            </SelectTrigger>
            <SelectContent>
              {lista.map((g) => (
                <SelectItem key={g.id} value={String(g.id)}>
                  {g.nombre} · {g.abiertos} {g.abiertos === 1 ? 'caso abierto' : 'casos abiertos'}
                  {/* #917: el reparto va por los recibidos en el mes, no por los abiertos. */}
                  {g.recibidos_mes != null && ` · ${g.recibidos_mes} ${g.recibidos_mes === 1 ? 'recibido' : 'recibidos'} este mes`}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <DialogoMotivo
          disparador={
            <Button variant="outline" disabled={!elegido} className="w-full">
              <UserRoundCog aria-hidden /> {accion}
            </Button>
          }
          titulo={`${accion} ${folio}`}
          descripcion={elegido ? `El caso pasa a ${elegido.nombre}. El motivo queda en el historial del caso y en la bitácora.` : ''}
          confirmar={accion}
          variante="default"
          regla={motivoCaso}
          accion={async (motivo) => {
            if (!elegido) return
            await reasignar.mutateAsync({ folio, data: { gestor: elegido.id, motivo } })
            await Promise.all([
              queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) }),
              queryClient.invalidateQueries({ queryKey: getBandejaQueryKey() }),
              queryClient.invalidateQueries({ queryKey: getGestoresActivosQueryKey() }),
              onCambio(),
            ])
            setGestor('')
            toast.success(`${folio} ${asignado ? 'reasignado' : 'asignado'} a ${elegido.nombre}`)
          }}
        />
      </div>
    </Panel>
  )
}
