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
import { useRegistrarPeriodoInhabil } from '@/lib/api/endpoints/administracion/administracion'
import { RegistrarPeriodoInhabilBody } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'

const MAX_DIAS = 31

const manana = () => {
  const d = new Date(Date.now() + 86_400_000)
  return d.toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })
}

/** Días naturales entre dos fechas ISO, contando ambos extremos. */
const largo = (desde: string, hasta: string) => (Date.parse(`${hasta}T12:00:00Z`) - Date.parse(`${desde}T12:00:00Z`)) / 86_400_000 + 1

const esquema = RegistrarPeriodoInhabilBody.extend({
  desde: z.iso.date('Elige la fecha inicial').refine((f) => f >= manana(), 'Solo a partir de mañana'),
  hasta: z.iso.date('Elige la fecha final'),
  motivo: z.string().trim().min(3, 'Escribe el motivo').max(120, 'Máximo 120 caracteres'),
}).superRefine((v, ctx) => {
  if (!v.desde || !v.hasta) return
  if (v.hasta < v.desde) ctx.addIssue({ code: 'custom', path: ['hasta'], message: 'No puede ser antes de la fecha inicial' })
  else if (largo(v.desde, v.hasta) > MAX_DIAS) ctx.addIssue({ code: 'custom', path: ['hasta'], message: `Un periodo dura como máximo ${MAX_DIAS} días` })
})

/** Periodo inhábil (vacaciones del personal, Semana Santa): guarda cada día de lunes a viernes del rango que aún no sea inhábil. */
export function DialogoPeriodoInhabil({ onHecho }: { onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const registrar = useRegistrarPeriodoInhabil()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { desde: manana(), hasta: manana(), motivo: '' } })

  async function enviar(data: z.output<typeof esquema>) {
    let dias = 0
    try {
      dias = (await registrar.mutateAsync({ data })).data.dias.length
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    toast.success(`Periodo inhábil agregado: ${data.motivo} (${dias} ${dias === 1 ? 'día' : 'días'})`)
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="outline">Agregar periodo inhábil</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Agregar periodo inhábil</DialogTitle>
          <DialogDescription>
            Vacaciones del personal, Semana Santa… Se guarda cada día de lunes a viernes del rango que aún no sea inhábil (hasta {MAX_DIAS} días).
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <Campo control={form.control} name="desde" etiqueta="Desde" type="date" min={manana()} />
            <Campo control={form.control} name="hasta" etiqueta="Hasta" type="date" min={manana()} />
            <Campo control={form.control} name="motivo" etiqueta="Motivo" placeholder="Vacaciones de diciembre del personal" />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Agregar periodo
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
