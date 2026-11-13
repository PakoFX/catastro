import { CheckCheck, Send, Trash2, Undo2 } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import {
  useAutorizarOrden,
  useDescartarTrazo,
  useEnviarOrden,
  useRegresarOrden,
  useTrazar,
} from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'

type Cambio = (d: DetalleOrdenOutput) => Promise<void>

/** Editor: guarda el trazo y lo envía, o descarta. Revalida en el servidor antes de guardar. */
export function AccionesEditor({ orden, vertices, listo, onCambio, onDescartar }: { orden: DetalleOrdenOutput; vertices: Vertice[]; listo: boolean; onCambio: Cambio; onDescartar: () => void }) {
  const trazar = useTrazar()
  const enviar = useEnviarOrden()
  const descartar = useDescartarTrazo()
  const ocupado = trazar.isPending || enviar.isPending || descartar.isPending

  async function enviarAAutorizacion() {
    try {
      await trazar.mutateAsync({ id: orden.id, data: { vertices } })
      await onCambio((await enviar.mutateAsync({ id: orden.id })).data)
      toast.success('Trazo enviado a autorización')
    } catch (e) {
      const p = interpretarError(e)
      toast.error(p.campos.vertices ?? p.detalle ?? 'No se pudo enviar el trazo')
    }
  }

  async function quitar() {
    if (!orden.borrador) return onDescartar()
    try {
      await onCambio((await descartar.mutateAsync({ id: orden.id })).data)
      onDescartar()
      toast.success('Borrador descartado')
    } catch (e) {
      toast.error(interpretarError(e).detalle ?? 'No se pudo descartar')
    }
  }

  return (
    <div className="mt-auto flex flex-wrap gap-3">
      <Button onClick={enviarAAutorizacion} disabled={!listo || ocupado}>
        <Send aria-hidden /> Enviar a autorización
      </Button>
      <Button variant="ghost" onClick={quitar} disabled={ocupado || (vertices.length === 0 && !orden.borrador)}>
        <Trash2 aria-hidden /> Descartar
      </Button>
    </div>
  )
}

/** Director (RF-EDI-04): autoriza (asigna clave y activa el predio) o regresa con motivo. */
export function AccionesDirector({ orden, onCambio }: { orden: DetalleOrdenOutput; onCambio: Cambio }) {
  const autorizar = useAutorizarOrden()
  const regresar = useRegresarOrden()
  const ot = `la orden ${orden.id}`
  return (
    <div className="mt-auto flex flex-wrap gap-3">
      <DialogoMotivo
        disparador={
          <Button>
            <CheckCheck aria-hidden /> Autorizar
          </Button>
        }
        titulo="Autorizar el trazo"
        descripcion="Se asigna la clave catastral, el predio queda activo con este trazo y el trámite se emite. No se puede deshacer."
        confirmar="Autorizar"
        variante="default"
        accion={async () => {
          const r = await autorizar.mutateAsync({ id: orden.id })
          await onCambio(r.data)
          toast.success(`Predio dado de alta con clave ${r.data.clave ?? ''}`)
        }}
      />
      <DialogoMotivo
        disparador={
          <Button variant="outline">
            <Undo2 aria-hidden /> Regresar al editor
          </Button>
        }
        titulo="Regresar el trazo"
        descripcion={`El editor verá el motivo y podrá corregir ${ot}.`}
        confirmar="Regresar"
        minimo={10}
        accion={async (motivo) => {
          await onCambio((await regresar.mutateAsync({ id: orden.id, data: { motivo } })).data)
          toast.success('Trazo regresado al editor')
        }}
      />
    </div>
  )
}
