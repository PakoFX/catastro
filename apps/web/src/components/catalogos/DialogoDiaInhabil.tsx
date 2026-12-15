import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useAgregarDia } from '@/lib/api/endpoints/administracion/administracion'
import { AgregarDiaBody } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'

const manana = () => {
  const d = new Date(Date.now() + 86_400_000)
  return d.toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })
}

const esquema = AgregarDiaBody.extend({
  fecha: z.iso.date('Elige la fecha').refine((f) => f >= manana(), 'Solo a partir de mañana'),
  motivo: z.string().trim().min(3, 'Escribe el motivo').max(120, 'Máximo 120 caracteres'),
})

/** Día inhábil nuevo: mueve las fechas límite de los trámites que se pidan después. */
export function DialogoDiaInhabil({ onHecho }: { onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const agregar = useAgregarDia()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { fecha: manana(), motivo: '' } })

  async function enviar(data: z.output<typeof esquema>) {
    try {
      await agregar.mutateAsync({ data })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    toast.success(`Día inhábil agregado: ${data.motivo}`)
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button>Agregar día inhábil</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Agregar día inhábil</DialogTitle>
          <DialogDescription>No cuenta para los 15 días hábiles de los trámites que se soliciten desde hoy.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <Campo control={form.control} name="fecha" etiqueta="Fecha" type="date" min={manana()} />
            <Campo control={form.control} name="motivo" etiqueta="Motivo" placeholder="Fiesta patronal de San José" />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Agregar
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
