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
import { TIPOS_TRAMITE as TRAMITES } from '@/lib/tramites'

const hoy = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })

const esquema = z.object({
  tipo_tramite: z.string().min(1, 'Elige el trámite'),
  concepto: z.string().trim().min(3, 'Escribe el concepto'),
  // Texto decimal exacto: el navegador no hace cuentas con dinero.
  monto: z.string().trim().regex(/^\d{1,9}(\.\d{1,2})?$/, 'Monto en pesos, por ejemplo 1015.50'),
  vigente_desde: z.iso.date('Elige la fecha').refine((f) => f >= hoy(), 'No puede empezar en el pasado'),
})

/**
 * Publica una versión nueva de una tarifa; la anterior se cierra un día antes y no se modifica. Con `fijo` (#860) es
 * «Cambiar precio» de un concepto que ya existe: solo pide el monto y desde cuándo.
 */
export function DialogoTarifa({ onHecho, fijo }: { onHecho: () => void; fijo?: { tipo_tramite: string; concepto: string } }) {
  const [abierto, setAbierto] = useState(false)
  const publicar = usePublicarTarifa()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { tipo_tramite: fijo?.tipo_tramite ?? '', concepto: fijo?.concepto ?? '', monto: '', vigente_desde: hoy() },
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
        {fijo ? (
          <Button variant="outline" size="sm" aria-label={`Cambiar el precio de ${fijo.concepto}`}>Cambiar precio</Button>
        ) : (
          <Button>Nuevo concepto</Button>
        )}
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{fijo ? `Cambiar el precio de «${fijo.concepto}»` : 'Nuevo concepto de tarifa'}</DialogTitle>
          <DialogDescription>
            {fijo
              ? 'El precio de hoy se cobra hasta un día antes de la fecha que elijas; después rige el nuevo. El de antes queda en el historial.'
              : 'Si el concepto ya existe en ese trámite, se publica como su precio nuevo.'}
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            {!fijo && (<>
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
            </>)}
            <div className="grid gap-x-4 sm:grid-cols-2">
              <Campo control={form.control} name="monto" etiqueta={fijo ? 'Precio nuevo (MXN)' : 'Monto (MXN)'} inputMode="decimal" className="font-mono" />
              <Campo control={form.control} name="vigente_desde" etiqueta="Vigente desde" type="date" />
            </div>
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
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
