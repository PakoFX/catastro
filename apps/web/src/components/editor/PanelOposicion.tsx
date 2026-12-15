import { Scale } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { detalleOrden, useEsperarControversia, useResolverControversia } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput, OposicionOrdenOutput, OposicionRecibidaOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { cuentaRegresiva } from '@/lib/ordenes'

const LADO = { comprador: 'del comprador', propietario: 'del propietario' } as const

/** RF-MOV-02: plazo de oposición del cambio de propietario y las oposiciones que llegaron, una por persona (#639). */
export function PanelOposicion({
  orden,
  oposicion: o,
  resuelve,
  onCambio,
}: {
  orden: DetalleOrdenOutput
  oposicion: OposicionOrdenOutput
  resuelve: boolean
  onCambio: (d: DetalleOrdenOutput) => Promise<void>
}) {
  const pendientes = o.oposiciones.filter((x) => !x.a_favor).length
  const perdida = o.oposiciones.some((x) => x.a_favor === 'propietario')
  const estado = perdida
    ? 'La controversia se resolvió a favor del propietario.'
    : pendientes
      ? `${pendientes === 1 ? 'Hay una oposición' : `Hay ${pendientes} oposiciones`} sin resolver: no se puede autorizar todavía.`
      : o.plazo_vencido
        ? `El plazo terminó${o.oposiciones.length ? ' y las oposiciones están resueltas' : ' sin oposición'}: ya se puede autorizar.`
        : `El propietario y los vecinos pueden oponerse hasta el ${formatoDia(o.plazo)}. ${cuentaRegresiva(o.dias_habiles_restantes)}.`
  return (
    <section aria-labelledby="oposicion" className="flex flex-col gap-2 text-b1">
      <h2 id="oposicion" className="text-sh1 font-semibold">
        Oposición al cambio
      </h2>
      <p role="status" className={pendientes && !perdida ? 'font-semibold text-warning-fg' : 'text-muted-foreground'}>
        {estado}
      </p>
      {o.oposiciones.length > 0 && (
        <ul className="flex flex-col gap-4">
          {o.oposiciones.map((x) => (
            <li key={x.id}>
              <Controversia orden={orden} oposicion={x} resuelve={resuelve} onCambio={onCambio} />
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function Controversia({
  orden,
  oposicion: o,
  resuelve,
  onCambio,
}: {
  orden: DetalleOrdenOutput
  oposicion: OposicionRecibidaOutput
  resuelve: boolean
  onCambio: (d: DetalleOrdenOutput) => Promise<void>
}) {
  const resolver = useResolverControversia()
  const esperar = useEsperarControversia()
  const alEsperar = async (data: { tipo: string; motivo: string; hasta: string | null }) => {
    await esperar.mutateAsync({ id: orden.id, data: { ...data, oposicion_id: o.id } })
    await onCambio((await detalleOrden(orden.id)).data)
    toast.success('Controversia en espera')
  }
  return (
    <div role="group" aria-label={`Oposición de ${o.opuesta_por}`} className="flex flex-col gap-2">
      <blockquote className="rounded-md border bg-muted p-3 text-sd">
        <p>{o.motivo}</p>
        <footer className="mt-1 text-muted-foreground">
          {o.opuesta_por} · {formatoFecha(o.opuesta_en)}
        </footer>
      </blockquote>
      {o.a_favor && (
        <p className="text-sd">
          Resuelta a favor {LADO[o.a_favor as keyof typeof LADO] ?? o.a_favor}: {o.motivo_resolucion}
        </p>
      )}
      {o.espera && !o.a_favor && (
        <p className="text-sd">
          {o.espera === 'juez' ? 'Espera lo que decida un juez' : `Espera pruebas hasta el ${formatoDia(o.espera_hasta)}`}: {o.espera_motivo}
        </p>
      )}
      {resuelve && !o.a_favor && (
        <div className="flex flex-wrap gap-3">
          <DialogoFormulario
            disparador={<Button variant="outline">Pedir pruebas</Button>}
            titulo="Faltan pruebas"
            descripcion="Se avisa al solicitante. El predio sigue en controversia."
            confirmar="Pedir pruebas"
            campos={[
              { nombre: 'motivo', etiqueta: 'Qué falta', tipo: 'area', minimo: 5 },
              { nombre: 'hasta', etiqueta: 'Fecha límite', tipo: 'date' },
            ]}
            accion={(v) => alEsperar({ tipo: 'pruebas', motivo: v.motivo!, hasta: v.hasta! })}
          />
          <DialogoMotivo
            disparador={<Button variant="outline">Esperar a un juez</Button>}
            titulo="Decide un juez"
            descripcion="El trámite queda en espera y el predio en controversia."
            confirmar="Dejar en espera"
            variante="default"
            minimo={5}
            accion={(motivo) => alEsperar({ tipo: 'juez', motivo, hasta: null })}
          />
          {(['comprador', 'propietario'] as const).map((a_favor) => (
            <DialogoMotivo
              key={a_favor}
              disparador={
                <Button variant="outline">
                  <Scale aria-hidden /> A favor {LADO[a_favor]}
                </Button>
              }
              titulo={`Resolver a favor ${LADO[a_favor]}`}
              descripcion={
                a_favor === 'comprador'
                  ? 'Si no queda otra oposición, el predio vuelve a activo. Podrás autorizar el cambio cuando venza el plazo.'
                  : 'La orden se cancela y el trámite del comprador se rechaza con tu motivo. No se puede deshacer.'
              }
              confirmar="Resolver"
              variante={a_favor === 'comprador' ? 'default' : 'destructive'}
              minimo={10}
              accion={async (motivo) => {
                await onCambio((await resolver.mutateAsync({ id: orden.id, data: { a_favor, motivo, oposicion_id: o.id } })).data)
                toast.success('Controversia resuelta')
              }}
            />
          ))}
        </div>
      )}
    </div>
  )
}
