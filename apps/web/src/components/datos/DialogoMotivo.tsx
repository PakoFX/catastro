import { zodResolver } from '@hookform/resolvers/zod'
import { useId, useRef, useState, type ComponentProps, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { interpretarError } from '@/lib/api/cliente'
import { conSugerencia } from '@/lib/motivos-sugeridos'

/**
 * Confirmación de una acción sensible. Con `minimo` (o una `regla` propia) pide un motivo (queda en la bitácora);
 * sin ellos, solo confirma. `accion` lanza; si truena, el error se pinta en el diálogo.
 */
export function DialogoMotivo({
  disparador,
  titulo,
  descripcion,
  cuando,
  sugerencias = [],
  confirmar,
  minimo,
  regla,
  etiqueta = 'Motivo',
  campo = 'motivo',
  variante = 'destructive',
  accion,
}: {
  disparador: ReactNode
  titulo: string
  descripcion: string
  /** Cuándo conviene esta acción y cuándo otra (devolver o rechazar). */
  cuando?: string
  /** Motivos frecuentes: al elegir uno se escribe en el campo y se puede editar. */
  sugerencias?: readonly string[]
  confirmar: string
  minimo?: number
  /** Regla propia del motivo, la misma que aplica la API (p. ej. `motivoCaso`, MIG-8); en lugar de `minimo`. */
  regla?: z.ZodType<string>
  /** Nombre del campo de texto, si no es un motivo. */
  etiqueta?: string
  /** Cómo llama la API al texto (p. ej. `titular_documento` en el cotejo, #675); sus errores van debajo del campo. */
  campo?: string
  variante?: ComponentProps<typeof Button>['variant']
  accion: (motivo: string) => Promise<unknown>
}) {
  const [abierto, setAbierto] = useState(false)
  // #1122: si solo se confirma (sin texto que escribir), el foco va al botón principal y Enter confirma.
  const confirmarRef = useRef<HTMLButtonElement>(null)
  const idSugerencias = useId()
  const esquema = z.object({
    motivo: regla ?? (minimo ? z.string().trim().min(minimo, etiqueta === 'Motivo' ? `Explica el motivo en al menos ${minimo} caracteres` : `Escribe al menos ${minimo} caracteres`).max(500, 'Máximo 500 caracteres') : z.string()),
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { motivo: '' } })

  async function enviar({ motivo }: z.infer<typeof esquema>) {
    try {
      await accion(motivo)
    } catch (e) {
      // #675: solo el error del campo que se escribe va debajo de él; cualquier otro (p. ej. un `motivo` que la API pide
      // al cambiar el estado del trámite, en un diálogo que no pide motivo) va aparte, sobre los botones, donde se lee.
      const error = interpretarError(e)
      const conCampo = !!(minimo || regla)
      const propio = conCampo ? error.campos[campo] : undefined
      if (propio) form.setError('motivo', { message: propio }, { shouldFocus: true })
      const otros = Object.entries(error.campos).filter(([c]) => !propio || c !== campo).map(([, m]) => m)
      if (otros.length > 0) form.setError('root', { message: otros.join(' ') })
      else if (!propio) form.setError('root', { message: error.detalle ?? error.message })
      return
    }
    setAbierto(false)
    form.reset()
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
      <DialogTrigger asChild>{disparador}</DialogTrigger>
      <DialogContent onOpenAutoFocus={(e) => {
        if (minimo || regla) return
        e.preventDefault()
        confirmarRef.current?.focus()
      }}>
        <DialogHeader>
          <DialogTitle>{titulo}</DialogTitle>
          <DialogDescription>
            {descripcion}
            {cuando && <span className="mt-2 block font-semibold text-foreground">{cuando}</span>}
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            {sugerencias.length > 0 && (
              <div role="group" aria-labelledby={idSugerencias} className="mb-2 flex flex-col gap-2">
                <p id={idSugerencias} className="text-sd text-muted-foreground">Elige una sugerencia y edítala, o escribe la tuya:</p>
                <div className="flex flex-wrap gap-2">
                  {sugerencias.map((s) => (
                    <Button key={s} type="button" variant="secondary" className="h-auto min-h-11 max-w-full shrink justify-start px-3 py-2 text-left text-sd font-normal whitespace-normal"
                      onClick={() => {
                        form.setValue('motivo', conSugerencia(String(form.getValues('motivo')), s, sugerencias), { shouldValidate: true, shouldDirty: true })
                        form.setFocus('motivo')
                      }}>
                      {s}
                    </Button>
                  ))}
                </div>
              </div>
            )}
            {(minimo || regla) && (
              <Campo control={form.control} name="motivo" etiqueta={etiqueta}>
                {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
              </Campo>
            )}
            {/* #685: el espacio reservado para un error general va bajo el campo, junto a los botones: arriba dejaba un
              hueco vacío entre la descripción y el campo (p. ej. en el cotejo de la escritura). */}
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button ref={confirmarRef} type="submit" variant={variante} disabled={form.formState.isSubmitting}>
                {confirmar}
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
