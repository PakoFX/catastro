import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { CAUSAS_BAJA } from '@/components/tramites/CasoTramite'
import { Button } from '@/components/ui/button'
import { useSolicitarMovimiento } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDireccion, formatoSuperficie } from '@/lib/formato'
import { useFormularioUnico } from '@/lib/envio'
import { tipoMovimiento } from '@/lib/fichas-servicios'
import { aplicarErrorApi } from '@/lib/formulario'

type TipoMovimiento = z.infer<typeof tipoMovimiento>

export const TEXTOS_MOVIMIENTO = {
  fusion: {
    titulo: 'Fusionar predios',
    descripcion:
      'Elige los predios colindantes que se unen con este. Deben estar en la misma manzana, tener los mismos propietarios y el predial al corriente. Se conserva la clave del lote menor.',
    enviar: 'Solicitar fusión',
    pasos: [
      'Elige los predios que se unen con este y «Solicitar fusión».',
      'Sube en el expediente los documentos que se piden.',
      'Un Gestor revisa los documentos y realizas el pago.',
      'El Gestor traza el predio unido en el mapa catastral.',
      'El Director autoriza: se conserva la clave del lote menor y los demás predios causan baja.',
    ],
  },
  subdivision: {
    titulo: 'Subdividir el predio',
    descripcion:
      'Necesitarás el plano de lotificación autorizado. El Gestor trazará cada lote y el Director asignará una clave a cada uno; el predio actual se da de baja.',
    enviar: 'Solicitar subdivisión',
    pasos: [
      'Revisa que sea el predio correcto y elige «Solicitar subdivisión».',
      'Sube en el expediente el plano de lotificación autorizado.',
      'Un Gestor revisa los documentos y realizas el pago.',
      'El Gestor traza cada lote en el mapa catastral; si hace falta, visita el predio.',
      'El Director autoriza: cada lote recibe su clave y el predio actual causa baja.',
    ],
  },
  baja: {
    titulo: 'Dar de baja el predio',
    descripcion:
      'El predio deja de existir en el padrón, pero su historial se conserva. Necesitas el predial al corriente; el Director autoriza la baja.',
    enviar: 'Solicitar baja',
    pasos: [
      'Elige la causa de la baja y «Solicitar baja». No tiene costo.',
      'Si el expediente pide documentos, súbelos y envíalo.',
      'Un Gestor revisa la solicitud.',
      'El Director autoriza la baja; la ficha histórica conserva la causa.',
    ],
  },
} as const satisfies Record<TipoMovimiento, { titulo: string; descripcion: string; enviar: string; pasos: readonly string[] }>

// #865: el radio sin elegir manda null; el mensaje en español lo pone `enviar`.
const esquema = z.object({ causa: z.string().nullable(), predios: z.array(z.uuid()).min(1, 'Elige al menos un predio colindante') })

/** RF-MOV-03/04/05: el ciudadano pide fusionar, subdividir o dar de baja un predio, en su propia pantalla. */
export function FormularioMovimiento({
  tipo,
  predio,
  predios,
  onSolicitado,
  onCancelar,
}: {
  tipo: TipoMovimiento
  predio: MiPredioOutput
  /** Fusión: los demás predios del ciudadano, para elegir (solo los suyos, EVE-1). */
  predios: MiPredioOutput[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  onCancelar: () => void
}) {
  const unaVez = useFormularioUnico()
  const movimiento = useSolicitarMovimiento()
  const fusion = tipo === 'fusion'
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { causa: '', predios: fusion ? [] : [predio.uuid] } })
  const elegidos = form.watch('predios')
  const otros = predios.filter((p) => p.uuid !== predio.uuid && p.estado === 'activo' && p.propio)
  const t = TEXTOS_MOVIMIENTO[tipo]

  async function enviar({ predios: elegidos, causa }: z.output<typeof esquema>) {
    if (tipo === 'baja' && !causa) return form.setError('causa', { message: 'Elige la causa de la baja' })
    try {
      const { data } = await movimiento.mutateAsync({ data: { tipo, predios: fusion ? [predio.uuid, ...elegidos] : [predio.uuid], causa: causa || null } })
      onSolicitado(data)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <div className="grid gap-6 lg:grid-cols-[minmax(0,3fr)_minmax(18rem,2fr)] lg:items-start lg:gap-10">
      {/* En pantalla ancha, los pasos del trámite van al lado del formulario; en el teléfono, primero. */}
      <section aria-labelledby="pasos-movimiento" className="rounded-xl bg-muted p-4 lg:order-last sm:p-5">
        <h2 id="pasos-movimiento" className="font-semibold">Cómo sigue</h2>
        <ol className="mt-2 flex list-decimal flex-col gap-2 pl-5 text-sd">
          {t.pasos.map((paso) => <li key={paso}>{paso}</li>)}
        </ol>
      </section>
      <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate className="flex min-w-0 flex-col gap-4">
        <section aria-labelledby="predio-movimiento" className="grid gap-1 rounded-xl border border-border p-4">
          <h2 id="predio-movimiento" className="font-semibold">{fusion ? 'Predio principal' : 'Predio'}</h2>
          <p className="font-mono text-sd wrap-anywhere">{predio.clave ? formatoClave(predio.clave) : 'Sin clave asignada'}</p>
          <p className="text-sd text-muted-foreground wrap-anywhere">
            {formatoDireccion(predio, { separador: ' ' })} · {formatoSuperficie(predio.superficie_m2)}
          </p>
        </section>
        {tipo === 'baja' && (
          <fieldset className="flex flex-col gap-2" aria-describedby="causa-error">
            <legend className="mb-1 font-semibold">Causa</legend>
            {Object.entries(CAUSAS_BAJA).map(([valor, etiqueta]) => (
              <label key={valor} className="flex min-h-12 items-center gap-3 rounded-md border px-3 py-2">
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
              <label key={p.uuid} className="flex min-h-12 items-center gap-3 rounded-md border px-3 py-2">
                <input
                  type="checkbox"
                  className="size-4 accent-primary"
                  checked={elegidos.includes(p.uuid)}
                  onChange={(e) =>
                    form.setValue('predios', e.target.checked ? [...elegidos, p.uuid] : elegidos.filter((u) => u !== p.uuid), { shouldValidate: true })
                  }
                />
                <span className="flex min-w-0 flex-col">
                  <span className="font-mono text-sd wrap-anywhere">{p.clave ? formatoClave(p.clave) : 'Sin clave asignada'}</span>
                  <span className="text-sd text-muted-foreground wrap-anywhere">
                    {formatoDireccion(p, { separador: ' ' })} · {formatoSuperficie(p.superficie_m2)}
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
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button type="button" variant="outline" onClick={onCancelar} disabled={form.formState.isSubmitting}>
            Cancelar
          </Button>
          <Button type="submit" disabled={form.formState.isSubmitting}>
            {t.enviar}
          </Button>
        </div>
        {/* Junto al botón: no empuja el formulario ni queda fuera de la vista. */}
        <ErrorFormulario mensaje={form.formState.errors.root?.message} className="min-h-0" />
      </form>
    </div>
  )
}
