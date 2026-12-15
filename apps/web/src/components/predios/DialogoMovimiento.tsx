import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { CAUSAS_BAJA } from '@/components/tramites/CasoTramite'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { useSolicitarMovimiento } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDireccion } from '@/lib/formato'
import { aplicarErrorApi } from '@/lib/formulario'

const TEXTOS = {
  fusion: {
    boton: 'Fusionar con otro predio',
    titulo: 'Fusionar predios',
    descripcion:
      'Elige los predios colindantes que se unen con este. Deben estar en la misma manzana, tener los mismos propietarios y el predial al corriente. Se conserva la clave del lote menor.',
  },
  subdivision: {
    boton: 'Subdividir',
    titulo: 'Subdividir el predio',
    descripcion:
      'Necesitarás el plano de lotificación autorizado. El Gestor trazará cada lote y el Director asignará una clave a cada uno; el predio actual se da de baja.',
  },
  baja: {
    boton: 'Dar de baja',
    titulo: 'Dar de baja el predio',
    descripcion:
      'El predio deja de existir en el padrón, pero su historial se conserva. Necesitas el predial al corriente; el Director autoriza la baja.',
  },
} as const

const ENVIAR = { fusion: 'Solicitar fusión', subdivision: 'Solicitar subdivisión', baja: 'Solicitar baja' } as const

// #865: el radio sin elegir manda null; el mensaje en español lo pone `enviar`.
const esquema = z.object({ causa: z.string().nullable(), predios: z.array(z.uuid()).min(1, 'Elige al menos un predio colindante') })

/** RF-MOV-03/04/05: el ciudadano pide fusionar, subdividir o dar de baja desde la ficha de su predio. */
export function DialogoMovimiento({
  tipo,
  predio,
  predios,
  onSolicitado,
  destacado,
  className,
}: {
  tipo: keyof typeof TEXTOS
  predio: string
  /** Fusión: los demás predios del ciudadano, para elegir (solo los suyos, EVE-1). */
  predios: MiPredioOutput[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  destacado?: boolean
  className?: string
}) {
  const [abierto, setAbierto] = useState(false)
  const movimiento = useSolicitarMovimiento()
  const fusion = tipo === 'fusion'
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { causa: '', predios: fusion ? [] : [predio] } })
  const elegidos = form.watch('predios')
  const otros = predios.filter((p) => p.uuid !== predio && p.estado === 'activo' && p.propio)
  const t = TEXTOS[tipo]

  async function enviar({ predios: elegidos, causa }: z.output<typeof esquema>) {
    if (tipo === 'baja' && !causa) return form.setError('causa', { message: 'Elige la causa de la baja' })
    try {
      const { data } = await movimiento.mutateAsync({ data: { tipo, predios: fusion ? [predio, ...elegidos] : [predio], causa: causa || null } })
      setAbierto(false)
      form.reset()
      onSolicitado(data)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
      <DialogTrigger asChild>
        <Button className={className} variant={destacado ? 'default' : 'outline'}>{t.boton}</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t.titulo}</DialogTitle>
          <DialogDescription>{t.descripcion}</DialogDescription>
        </DialogHeader>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-3">
          {tipo === 'baja' && (
            <fieldset className="flex flex-col gap-2" aria-describedby="causa-error">
              <legend className="mb-1 font-semibold">Causa</legend>
              {Object.entries(CAUSAS_BAJA).map(([valor, etiqueta]) => (
                <label key={valor} className="flex items-center gap-3 rounded-md border px-3 py-2">
                  <input type="radio" value={valor} className="size-4 accent-primary" {...form.register('causa', { onChange: () => form.clearErrors('causa') })} />
                  {etiqueta}
                </label>
              ))}
              <p id="causa-error" role="alert" className="min-h-[19px] text-sd text-destructive">
                {form.formState.errors.causa?.message}
              </p>
            </fieldset>
          )}
          {fusion && (
            <fieldset className="flex flex-col gap-2" aria-describedby="predios-error">
              <legend className="mb-1 font-semibold">Tus otros predios</legend>
              {otros.length === 0 && <p className="text-sd text-muted-foreground">No tienes otros predios activos.</p>}
              {otros.map((p) => (
                <label key={p.uuid} className="flex items-center gap-3 rounded-md border px-3 py-2">
                  <input
                    type="checkbox"
                    className="size-4 accent-primary"
                    checked={elegidos.includes(p.uuid)}
                    onChange={(e) =>
                      form.setValue('predios', e.target.checked ? [...elegidos, p.uuid] : elegidos.filter((u) => u !== p.uuid), { shouldValidate: true })
                    }
                  />
                  <span className="flex flex-col">
                    <span className="font-mono text-sd">{formatoClave(p.clave)}</span>
                    <span className="text-sd text-muted-foreground">
                      {formatoDireccion(p, { separador: ' ' })} · {p.superficie_m2} m²
                    </span>
                  </span>
                </label>
              ))}
            </fieldset>
          )}
          {/* Fila reservada: el rechazo de la API (no colindan, adeudo…) no empuja los botones. */}
          <p id="predios-error" role="alert" className="min-h-[19px] text-sd text-destructive">
            {form.formState.errors.predios?.message}
          </p>
          <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
              Cancelar
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting}>
              {ENVIAR[tipo]}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
