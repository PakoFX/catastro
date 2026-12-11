import { zodResolver } from '@hookform/resolvers/zod'
import { CalendarX2, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useCancelarTarifa, useCerrarTarifa } from '@/lib/api/endpoints/administracion/administracion'
import type { TarifaFila } from '@/lib/api/modelos/tarifaFila.zod'
import { aplicarErrorApi } from '@/lib/formulario'

const hoy = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })

/**
 * #625: lo que se puede corregir de una versión. La que todavía no entra en vigor se cancela; la que no tiene fin
 * recibe un último día de cobro. Las demás son historia y no tienen acciones.
 */
export function AccionesTarifa({ tarifa, onHecho }: { tarifa: TarifaFila; onHecho: (mensaje: string) => void }) {
  const cancelar = useCancelarTarifa()
  const programada = tarifa.vigencia_desde > hoy()
  const abierta = tarifa.vigencia_hasta == null
  if (!programada && !abierta) return null
  return (
    <div className="flex justify-end gap-1">
      {abierta && <DialogoFinTarifa tarifa={tarifa} onHecho={() => onHecho('Tarifa con fecha de fin')} />}
      {programada && (
        <DialogoMotivo
          disparador={
            <Button variant="ghost" size="icon" aria-label={`Cancelar la versión de ${tarifa.concepto}`} title="Cancelar versión" className="text-destructive">
              <Trash2 aria-hidden />
            </Button>
          }
          titulo="Cancelar esta versión"
          descripcion={`«${tarifa.concepto}» todavía no entra en vigor. Se borra y la versión anterior, si la hay, vuelve a quedar como estaba.`}
          confirmar="Cancelar versión"
          accion={() => cancelar.mutateAsync({ id: tarifa.id }).then(() => onHecho('Versión cancelada'))}
        />
      )}
    </div>
  )
}

function DialogoFinTarifa({ tarifa, onHecho }: { tarifa: TarifaFila; onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const cerrar = useCerrarTarifa()
  const minimo = tarifa.vigencia_desde > hoy() ? tarifa.vigencia_desde : hoy()
  const esquema = z.object({
    ultimo_dia: z.iso.date('Elige la fecha').refine((f) => f >= minimo, 'Elige hoy o una fecha posterior al inicio de la vigencia'),
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { ultimo_dia: minimo } })

  async function enviar(data: z.infer<typeof esquema>) {
    try {
      await cerrar.mutateAsync({ id: tarifa.id, data })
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
        <Button variant="ghost" size="icon" aria-label={`Ponerle fin a ${tarifa.concepto}`} title="Ponerle fin">
          <CalendarX2 aria-hidden />
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Dejar de cobrar «{tarifa.concepto}»</DialogTitle>
          <DialogDescription>Se cobra hasta el día que elijas, incluido. Después deja de sumarse a los cobros nuevos.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo control={form.control} name="ultimo_dia" etiqueta="Último día de cobro" type="date" />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>Volver</Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>Ponerle fin</Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
