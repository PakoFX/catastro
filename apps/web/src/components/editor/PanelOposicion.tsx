import { Scale } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { useResolverControversia } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput, OposicionOrdenOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'

const LADO = { comprador: 'del comprador', propietario: 'del propietario' } as const

/** RF-MOV-02: plazo de oposición del cambio de propietario y, si el propietario se opuso, la controversia. */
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
  const resolver = useResolverControversia()
  const estado = o.a_favor
    ? `Controversia resuelta a favor ${LADO[o.a_favor as keyof typeof LADO] ?? o.a_favor}: ${o.motivo_resolucion}`
    : o.opuesta_por
      ? 'El propietario se opuso: resuelve la controversia antes de autorizar.'
      : o.plazo_vencido
        ? 'El plazo terminó sin oposición: ya se puede autorizar.'
        : `El propietario puede oponerse hasta el ${formatoDia(o.plazo)}; autoriza después.`
  return (
    <section aria-labelledby="oposicion" className="flex flex-col gap-2 text-b1">
      <h2 id="oposicion" className="text-sh1 font-semibold">
        Oposición del propietario
      </h2>
      <p role="status" className={o.opuesta_por && !o.a_favor ? 'font-semibold text-warning-fg' : 'text-muted-foreground'}>
        {estado}
      </p>
      {o.opuesta_por && (
        <blockquote className="rounded-md border bg-muted p-3 text-sd">
          <p>{o.motivo}</p>
          <footer className="mt-1 text-muted-foreground">
            {o.opuesta_por} · {formatoFecha(o.opuesta_en)}
          </footer>
        </blockquote>
      )}
      {resuelve && o.opuesta_por && !o.a_favor && (
        <div className="flex flex-wrap gap-3">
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
                  ? 'El predio vuelve a activo y después autorizas el cambio.'
                  : 'La orden se cancela y el trámite del comprador se rechaza con tu motivo. No se puede deshacer.'
              }
              confirmar="Resolver"
              variante={a_favor === 'comprador' ? 'default' : 'destructive'}
              minimo={10}
              accion={async (motivo) => {
                await onCambio((await resolver.mutateAsync({ id: orden.id, data: { a_favor, motivo } })).data)
                toast.success('Controversia resuelta')
              }}
            />
          ))}
        </div>
      )}
    </section>
  )
}
