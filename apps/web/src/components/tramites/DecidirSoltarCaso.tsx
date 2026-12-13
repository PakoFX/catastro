import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import {
  getBandejaQueryKey,
  getCasoTramiteQueryKey,
  getCasoTramiteQueryOptions,
  getGestoresActivosQueryKey,
  getSolicitudesSoltarCasosQueryKey,
  useDecidirSoltarCaso,
  useGestoresActivos,
} from '@/lib/api/endpoints/tramites/tramites'
import { textoError } from '@/lib/api/cliente'
import { formatoFecha } from '@/lib/formato'
import { motivoCaso } from '@/lib/motivo'

const SISTEMA = 'sistema'

/**
 * #926 (RF-CAS-06): el Gestor pidió soltar el caso. El Director o el Administrador lo aprueba (elige a otro Gestor o deja
 * que el sistema elija) o lo rechaza con motivo. El caso nunca se queda sin Gestor.
 */
export function DecidirSoltarCaso({ folio, onCambio }: { folio: string; onCambio: () => Promise<unknown> }) {
  const queryClient = useQueryClient()
  const pedido = useQuery(getCasoTramiteQueryOptions(folio)).data?.data.soltar_pedido
  const gestores = useGestoresActivos({ folio }, { query: { enabled: !!pedido } })
  const decidir = useDecidirSoltarCaso()
  const [gestor, setGestor] = useState(SISTEMA)
  if (!pedido) return null
  const lista = gestores.data?.data ?? []
  const elegido = lista.find((g) => String(g.id) === gestor)

  async function hecho(mensaje: string) {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) }),
      queryClient.invalidateQueries({ queryKey: getSolicitudesSoltarCasosQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getBandejaQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getGestoresActivosQueryKey() }),
      onCambio(),
    ])
    setGestor(SISTEMA)
    toast.success(mensaje)
  }

  return (
    <Panel titulo="Solicitud para soltar el caso" className="@container min-w-0 gap-3">
      <p className="wrap-anywhere text-b1">
        <span className="font-semibold">{pedido.gestor}</span> pidió soltarlo el {formatoFecha(pedido.pedido_en)}: {pedido.motivo}
      </p>
      <p className="text-sd text-muted-foreground">Mientras decides, lo sigue llevando. Si lo apruebas, pasa en ese momento al Gestor que elijas.</p>
      <div className="grid gap-3 @md:grid-cols-[minmax(0,1fr)_auto_auto] @md:items-end">
        <div className="grid min-w-0 gap-1.5">
          <Label htmlFor="soltar-gestor">Gestor que lo recibe</Label>
          <Select value={gestor} onValueChange={setGestor}>
            <SelectTrigger id="soltar-gestor" className="w-full min-w-0 *:data-[slot=select-value]:min-w-0">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value={SISTEMA}>Que lo elija el sistema (el que menos casos recibió este mes)</SelectItem>
              {lista.map((g) => (
                <SelectItem key={g.id} value={String(g.id)}>
                  {g.nombre} · {g.abiertos} {g.abiertos === 1 ? 'caso abierto' : 'casos abiertos'}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <Button
          disabled={decidir.isPending || (gestor !== SISTEMA && !elegido)}
          onClick={() =>
            void decidir
              .mutateAsync({ folio, data: { aprobar: true, gestor: elegido?.id ?? null } })
              .then((r) => hecho(`${folio} pasó a ${r.data.asignado ?? 'otro Gestor'}`), (e: unknown) => toast.error(textoError(e)))
          }
        >
          Aprobar
        </Button>
        <DialogoMotivo
          disparador={<Button variant="outline">Rechazar</Button>}
          titulo={`Rechazar la solicitud de ${folio}`}
          descripcion={`El caso sigue con ${pedido.gestor}. Le llega el motivo en sus avisos y queda en el historial del caso.`}
          confirmar="Rechazar"
          variante="default"
          regla={motivoCaso}
          accion={async (motivo) => {
            await decidir.mutateAsync({ folio, data: { aprobar: false, motivo } })
            await hecho(`El caso sigue con ${pedido.gestor}`)
          }}
        />
      </div>
    </Panel>
  )
}
