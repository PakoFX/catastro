import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ComponentProps, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { interpretarError } from '@/lib/api/cliente'

/**
 * Confirmación de una acción sensible. Con `minimo` (o una `regla` propia) pide un motivo (queda en la bitácora);
 * sin ellos, solo confirma. `accion` lanza; si truena, el error se pinta en el diálogo.
 */
export function DialogoMotivo({
  disparador,
  titulo,
  descripcion,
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
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{titulo}</DialogTitle>
          <DialogDescription>{descripcion}</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            {(minimo || regla) && (
              <Campo control={form.control} name="motivo" etiqueta={etiqueta}>
                {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
              </Campo>
            )}
            {/* #685: el espacio reservado para un error general va bajo el campo, junto a los botones: arriba dejaba un
              hueco vacío entre la descripción y el campo (p. ej. en el cotejo de la escritura). */}
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" variant={variante} disabled={form.formState.isSubmitting}>
                {confirmar}
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
