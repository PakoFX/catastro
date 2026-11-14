import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useSolicitarAlta } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudAlta } from '@/lib/api/modelos/solicitudAlta.zod'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = SolicitudAlta.omit({ colonia_id: true }).extend({
  tipo_predio: z.enum(['urbano', 'suburbano', 'rural'], 'Elige el tipo de predio'),
  superficie_m2: z
    .string()
    .trim()
    .regex(/^\d{1,8}(\.\d{1,2})?$/, 'Escribe los m² de tu escritura, con hasta 2 decimales')
    .refine((v) => Number(v) > 0, 'La superficie debe ser mayor a cero'),
  domicilio: z.string().trim().min(5, 'Escribe la calle y el número'),
})

/** RF-MOV-01: el ciudadano pide el alta de un predio que aún no aparece en el padrón. */
export function DialogoAlta({ onSolicitado }: { onSolicitado: (t: DetalleTramiteOutput) => void }) {
  const [abierto, setAbierto] = useState(false)
  const alta = useSolicitarAlta()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { tipo_predio: 'urbano' as const, superficie_m2: '', domicilio: '' },
  })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await alta.mutateAsync({ data: datos })
      setAbierto(false)
      form.reset()
      onSolicitado(data)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button variant="outline">Agregar predio</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Dar de alta un predio</DialogTitle>
          <DialogDescription>
            Para predios que aún no están en el padrón. Después subes tu INE, la escritura y un croquis; ventanilla los revisa y un
            editor traza el predio en el mapa.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <CampoOpciones
              control={form.control}
              name="tipo_predio"
              etiqueta="Tipo de predio"
              opciones={[
                { valor: 'urbano', etiqueta: 'Urbano' },
                { valor: 'suburbano', etiqueta: 'Suburbano' },
                { valor: 'rural', etiqueta: 'Rural' },
              ]}
            />
            <Campo control={form.control} name="superficie_m2" etiqueta="Superficie según la escritura (m²)" inputMode="decimal" autoComplete="off" />
            <Campo control={form.control} name="domicilio" etiqueta="Calle y número" autoComplete="street-address" />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Solicitar alta
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
