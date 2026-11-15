import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ComponentProps } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { useAbrirCambioZona } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleOrdenOutput } from '@/lib/api/modelos'
import { SolicitudCambioZona } from '@/lib/api/modelos/solicitudCambioZona.zod'
import { claveCatastral } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { ZONAS } from '@/lib/ordenes'

const esquema = SolicitudCambioZona.extend({
  clave: claveCatastral,
  tipo_zona: z.enum(['urbana', 'suburbana', 'rural'], 'Elige la zona nueva'),
  motivo: z.string().trim().min(10, 'Explica el motivo en al menos 10 caracteres').max(2000, 'Máximo 2000 caracteres'),
})

/** Ventanilla abre de oficio el cambio de zona de un predio; lo autoriza el Director. */
export function DialogoCambioZona({ onAbierta }: { onAbierta: (o: DetalleOrdenOutput) => void }) {
  const [abierto, setAbierto] = useState(false)
  const abrir = useAbrirCambioZona()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { clave: '', tipo_zona: 'suburbana' as const, motivo: '' },
  })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await abrir.mutateAsync({ data: datos })
      setAbierto(false)
      form.reset()
      onAbierta(data)
    } catch (e) {
      // Inactivo, sin propietario u otro movimiento: es sobre ese predio, va bajo la clave.
      const error = aplicarErrorApi(form, e)
      if (error.status === 409) {
        form.clearErrors('root')
        form.setError('clave', { message: error.detalle ?? error.message })
      }
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button>Cambio de zona</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Cambio de zona de un predio</DialogTitle>
          <DialogDescription>Solo cambia ese predio, no su región. La orden llega al Director para autorizar.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo control={form.control} name="clave" etiqueta="Clave catastral" autoComplete="off" inputMode="numeric" className="font-mono" />
            <CampoOpciones control={form.control} name="tipo_zona" etiqueta="Zona nueva" opciones={ZONAS} />
            <Campo control={form.control} name="motivo" etiqueta="Motivo" ayuda="Dictamen, obra o uso real; queda en la ficha del predio.">
              {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
            </Campo>
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Enviar al Director
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
