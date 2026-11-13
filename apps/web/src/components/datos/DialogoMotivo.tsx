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
 * Confirmación de una acción sensible. Con `minimo` pide un motivo (queda en la bitácora);
 * sin él, solo confirma. `accion` lanza; si truena, el error se pinta en el diálogo.
 */
export function DialogoMotivo({
  disparador,
  titulo,
  descripcion,
  confirmar,
  minimo,
  variante = 'destructive',
  accion,
}: {
  disparador: ReactNode
  titulo: string
  descripcion: string
  confirmar: string
  minimo?: number
  variante?: ComponentProps<typeof Button>['variant']
  accion: (motivo: string) => Promise<unknown>
}) {
  const [abierto, setAbierto] = useState(false)
  const esquema = z.object({
    motivo: minimo ? z.string().trim().min(minimo, `Explica el motivo en al menos ${minimo} caracteres`).max(500, 'Máximo 500 caracteres') : z.string(),
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { motivo: '' } })

  async function enviar({ motivo }: z.infer<typeof esquema>) {
    try {
      await accion(motivo)
    } catch (e) {
      aplicarErrorApi(form, e)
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
            {minimo && (
              <Campo control={form.control} name="motivo" etiqueta="Motivo">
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
