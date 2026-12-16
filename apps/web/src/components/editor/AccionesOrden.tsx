import { useQueryClient } from '@tanstack/react-query'
import { Ban, CheckCheck, Send, Trash2, Undo2 } from 'lucide-react'
import { useRef } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import {
  getDetalleOrdenQueryKey,
  useAutorizarOrden,
  useDescartarTrazo,
  useDevolverOrden,
  useEnviarOrden,
  useRechazarOrden,
  useRegresarOrden,
  useTrazar,
} from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput } from '@/lib/api/modelos'
import { motivoCaso } from '@/lib/motivo'
import { MOTIVOS_RECHAZO_TRAMITE, MOTIVOS_REGRESAR_TRAZO, motivosDevolverMovimiento } from '@/lib/motivos-sugeridos'
import { esperaParaAutorizar, folioOt, type Vertice } from '@/lib/ordenes'
import { TIPOS_TRAMITE } from '@/lib/tramites'

type Cambio = (d: DetalleOrdenOutput) => Promise<void>

/** Editor: guarda el trazo y lo envía, o descarta. Revalida en el servidor antes de guardar. */
export function AccionesEditor({ orden, lotes, listo, onCambio, onDescartar }: { orden: DetalleOrdenOutput; lotes: Vertice[][]; listo: boolean; onCambio: Cambio; onDescartar: () => void }) {
  const trazar = useTrazar()
  const enviar = useEnviarOrden()
  const queryClient = useQueryClient()
  const descartar = useDescartarTrazo()
  const ocupado = trazar.isPending || enviar.isPending || descartar.isPending
  // El estado de la mutación llega un render tarde: un doble clic alcanzaba a mandar dos PUT y dos «enviar».
  const enCurso = useRef(false)

  async function enviarAAutorizacion() {
    if (enCurso.current) return
    enCurso.current = true
    try {
      // Con la huella de lo que se cargó: si otra pestaña u otra persona guardó entretanto, la API responde 409 y no lo pisa.
      await trazar.mutateAsync({ id: orden.id, data: { poligonos: lotes, version: orden.version_borrador } })
      await onCambio((await enviar.mutateAsync({ id: orden.id })).data)
      toast.success('Trazo enviado a autorización')
    } catch (e) {
      const p = interpretarError(e)
      if (p.status === 409 && p.detalle?.includes('otra pestaña')) {
        toast.error(p.detalle, {
          duration: Infinity,
          action: { label: 'Recargar la orden', onClick: () => void queryClient.invalidateQueries({ queryKey: getDetalleOrdenQueryKey(orden.id) }) },
        })
        return
      }
      toast.error(p.campos.poligonos ?? p.detalle ?? 'No se pudo enviar el trazo')
    } finally {
      enCurso.current = false
    }
  }

  async function quitar() {
    if (!orden.lotes.length) return onDescartar()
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
      <Button
        onClick={enviarAAutorizacion}
        disabled={!listo || ocupado}
        className={orden.tipo === 'fusion' ? 'h-auto min-h-12 py-2 whitespace-normal' : undefined}
      >
        <Send aria-hidden /> {orden.tipo === 'fusion' ? 'Confirmar unión y enviar al Director' : 'Enviar a autorización'}
      </Button>
      {/* En la fusión la unión la propone el sistema: no hay trazo propio que descartar. */}
      {orden.tipo !== 'fusion' && (
        <Button variant="ghost" onClick={quitar} disabled={ocupado || (lotes.length === 0 && !orden.lotes.length)}>
          <Trash2 aria-hidden /> Descartar
        </Button>
      )}
    </div>
  )
}

/** Director (RF-EDI-04): autoriza (asigna clave y activa el predio) o regresa con motivo. */
export function AccionesDirector({ orden, onCambio }: { orden: DetalleOrdenOutput; onCambio: Cambio }) {
  const autorizar = useAutorizarOrden()
  const regresar = useRegresarOrden()
  const devolver = useDevolverOrden()
  const queryClient = useQueryClient()
  const ot = `la orden ${folioOt(orden.id, orden.abierta_en)}`
  const espera = esperaParaAutorizar(orden.oposicion)
  return (
    <div className="mt-auto flex flex-wrap gap-3">
      {espera && (
        <p id="espera-autorizar" role="status" className="w-full text-sd text-muted-foreground">
          {espera}
        </p>
      )}
      <DialogoMotivo
        disparador={
          <Button disabled={!!espera} aria-describedby={espera ? 'espera-autorizar' : undefined}>
            <CheckCheck aria-hidden /> Autorizar
          </Button>
        }
        titulo={orden.tipo === 'baja' ? 'Autorizar la baja' : orden.tipo === 'cambio_propietario' ? 'Autorizar el cambio de propietario' : orden.tipo === 'cambio_zona' ? 'Autorizar el cambio de zona' : 'Autorizar el trazo'}
        descripcion={
          orden.tipo === 'cambio_propietario'
            ? `El predio pasará a nombre de ${orden.titular}${orden.cambio ? ` con el ${Number(orden.cambio.porcentaje)} %` : ''} y el trámite se emite. No se puede deshacer.`
            : 'Se aplican los cambios al padrón (claves, bajas, geometrías o propietario) y el trámite se emite. No se puede deshacer.'
        }
        confirmar="Autorizar"
        variante="default"
        accion={async () => {
          const r = await autorizar.mutateAsync({ id: orden.id })
          await onCambio(r.data)
          const claves = r.data.predios.filter((p) => p.rol === 'resultado').map((p) => p.clave)
          toast.success(claves.length ? `Movimiento autorizado: ${claves.join(', ')}` : orden.tipo === 'baja' ? 'Baja autorizada' : `${TIPOS_TRAMITE[orden.tipo] ?? 'Movimiento'} autorizado`)
        }}
      />
      {/* RF-CAS-04 (#236): baja y cambio de propietario no tienen trazo; se devuelven al Gestor. */}
      {['baja', 'cambio_propietario'].includes(orden.tipo) && <DialogoMotivo
        disparador={
          <Button variant="outline">
            <Undo2 aria-hidden /> Devolver al Gestor
          </Button>
        }
        titulo="Devolver al Gestor"
        descripcion={`El Gestor verá el motivo, pedirá al solicitante lo que haga falta y reenviará ${ot}.`}
        cuando="Devuélvelo si se puede corregir. Si no tiene arreglo, usa «Rechazar»."
        sugerencias={motivosDevolverMovimiento(orden.tipo)}
        confirmar="Devolver"
        regla={motivoCaso}
        accion={async (motivo) => {
          await devolver.mutateAsync({ id: orden.id, data: { motivo } })
          toast.success('Devuelto al Gestor')
          await queryClient.invalidateQueries()
        }}
      />}
      {/* Baja y cambio de propietario no tienen trazo que regresar. */}
      {!['baja', 'cambio_propietario', 'cambio_zona'].includes(orden.tipo) && <DialogoMotivo
        disparador={
          <Button variant="outline">
            <Undo2 aria-hidden /> Regresar al editor
          </Button>
        }
        titulo="Regresar el trazo"
        descripcion={`El editor verá el motivo y podrá corregir ${ot}.`}
        cuando="Regrésalo si el trazo se puede corregir. Si el trámite no tiene arreglo, usa «Rechazar»."
        sugerencias={MOTIVOS_REGRESAR_TRAZO}
        confirmar="Regresar"
        minimo={10}
        accion={async (motivo) => {
          await onCambio((await regresar.mutateAsync({ id: orden.id, data: { motivo } })).data)
          toast.success('Trazo regresado al editor')
        }}
      />}
      <RechazarOrden orden={orden} />
    </div>
  )
}

/**
 * Director: rechaza en definitiva. #696: también en una OT abierta o en trazo; sin el botón, un alta abierta por error
 * se quedaba atorada aunque el servidor sí la rechaza.
 */
export function RechazarOrden({ orden }: { orden: DetalleOrdenOutput }) {
  const rechazar = useRechazarOrden()
  const queryClient = useQueryClient()
  return (
    <DialogoMotivo
      disparador={
        <Button variant="outline" className="text-destructive">
          <Ban aria-hidden /> Rechazar
        </Button>
      }
      titulo="Rechazar en definitiva"
      descripcion="El trámite termina. Si se cobró y el plano no se hizo, el pago se devuelve."
      cuando="Solo si no tiene arreglo: no se puede reabrir."
      sugerencias={MOTIVOS_RECHAZO_TRAMITE}
      confirmar="Rechazar"
      regla={motivoCaso}
      accion={async (motivo) => {
        await rechazar.mutateAsync({ id: orden.id, data: { motivo } })
        toast.success('Trámite rechazado')
        await queryClient.invalidateQueries()
      }}
    />
  )
}
