import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { useDescartarTrabajo } from '@/lib/api/endpoints/trabajos/trabajos'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = z.object({ motivo: z.string().trim().min(10, 'Explica en al menos 10 caracteres por qué se descarta') })

/** Descartar un trabajo fallido exige motivo; queda en la bitácora con quién lo hizo. */
export function DialogoDescartar({ id, onHecho }: { id: number; onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const descartar = useDescartarTrabajo()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { motivo: '' } })

  async function enviar({ motivo }: z.infer<typeof esquema>) {
    try {
      await descartar.mutateAsync({ id, data: { motivo } })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="outline" size="sm">
          Descartar
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Descartar el trabajo #{id}</DialogTitle>
          <DialogDescription>Ya no se reintentará. El motivo y tu usuario quedan en la bitácora.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo control={form.control} name="motivo" etiqueta="Motivo">
              {(p) => <Textarea rows={3} {...(p as React.ComponentProps<'textarea'>)} />}
            </Campo>
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" variant="destructive" disabled={form.formState.isSubmitting}>
                Descartar trabajo
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
