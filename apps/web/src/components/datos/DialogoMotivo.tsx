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
import { aplicarErrorApi } from '@/lib/formulario'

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
      // Un error de otro campo (p. ej. el cotejo del titular) no tiene dónde pintarse: va arriba del formulario.
      const otros = Object.entries(aplicarErrorApi(form, e).campos).filter(([c]) => c !== 'motivo')
      if (otros.length > 0) form.setError('root', { message: otros.map(([, m]) => m).join(' ') })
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
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            {(minimo || regla) && (
              <Campo control={form.control} name="motivo" etiqueta={etiqueta}>
                {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
              </Campo>
            )}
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
