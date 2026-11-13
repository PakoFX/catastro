import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { usePublicarTarifa } from '@/lib/api/endpoints/administracion/administracion'
import { aplicarErrorApi } from '@/lib/formulario'

export const TRAMITES: Record<string, string> = {
  cedula: 'Cédula catastral',
  no_adeudo: 'Constancia de no adeudo',
  alta: 'Alta de predio',
  cambio_propietario: 'Cambio de propietario',
  fusion: 'Fusión',
  subdivision: 'Subdivisión',
  baja: 'Baja',
  cambio_zona: 'Cambio de zona',
}

const hoy = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })

const esquema = z.object({
  tipo_tramite: z.string().min(1, 'Elige el trámite'),
  concepto: z.string().trim().min(3, 'Escribe el concepto'),
  // Texto decimal exacto: el navegador no hace cuentas con dinero.
  monto: z.string().trim().regex(/^\d{1,9}(\.\d{1,2})?$/, 'Monto en pesos, por ejemplo 1015.50'),
  vigente_desde: z.iso.date('Elige la fecha').refine((f) => f >= hoy(), 'No puede empezar en el pasado'),
})

/** Publica una versión nueva de una tarifa; la anterior se cierra un día antes y no se modifica. */
export function DialogoTarifa({ onHecho }: { onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const publicar = usePublicarTarifa()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { tipo_tramite: '', concepto: '', monto: '', vigente_desde: hoy() },
  })

  async function enviar(data: z.infer<typeof esquema>) {
    try {
      await publicar.mutateAsync({ data })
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
        <Button>Nueva versión de tarifa</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Nueva versión de tarifa</DialogTitle>
          <DialogDescription>La versión vigente se cierra un día antes de la fecha de inicio; su monto nunca se modifica.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <FormField
              control={form.control}
              name="tipo_tramite"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>Trámite</FormLabel>
                  <Select value={field.value} onValueChange={(v) => (field.onChange(v), form.getValues('concepto') || form.setValue('concepto', TRAMITES[v] ?? ''))}>
                    <FormControl>
                      <SelectTrigger className="w-full">
                        <SelectValue placeholder="Elige el trámite" />
                      </SelectTrigger>
                    </FormControl>
                    <SelectContent>
                      {Object.entries(TRAMITES).map(([v, e]) => (
                        <SelectItem key={v} value={v}>{e}</SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <FormMessage />
                </FormItem>
              )}
            />
            <Campo control={form.control} name="concepto" etiqueta="Concepto" />
            <div className="grid gap-x-4 sm:grid-cols-2">
              <Campo control={form.control} name="monto" etiqueta="Monto (MXN)" inputMode="decimal" className="font-mono" />
              <Campo control={form.control} name="vigente_desde" etiqueta="Vigente desde" type="date" />
            </div>
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>Cancelar</Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>Publicar</Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
