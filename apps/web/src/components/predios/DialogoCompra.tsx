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
import { useSolicitarCambioPropietario } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { SolicitudCambioPropietario } from '@/lib/api/modelos/solicitudCambioPropietario.zod'
import { claveCatastral } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = SolicitudCambioPropietario.extend({
  clave: claveCatastral,
  motivo: z.enum(['compra', 'herencia', 'sentencia'], 'Elige el motivo'),
  porcentaje: z.coerce.number('Escribe un número').gt(0, 'Va de 0.01 a 100').max(100, 'Va de 0.01 a 100'),
  transmite: z.string().trim().optional(),
}).refine((d) => d.porcentaje === 100 || !!d.transmite, { path: ['transmite'], message: 'Escribe la CURP o el RFC de quien transmite' })

/** RF-MOV-11: por compra, herencia o sentencia; no muestra nada del predio hasta que se autoriza. */
export function DialogoCompra({
  abiertoAlInicio = false,
  onSolicitado,
}: {
  /** #955: llega abierto desde el asistente. */
  abiertoAlInicio?: boolean
  onSolicitado: (t: DetalleTramiteOutput) => void
}) {
  const [abierto, setAbierto] = useState(abiertoAlInicio)
  const solicitar = useSolicitarCambioPropietario()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { clave: '', motivo: 'compra' as const, porcentaje: 100, transmite: '' } })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await solicitar.mutateAsync({ data: { ...datos, transmite: datos.transmite || null } })
      setAbierto(false)
      form.reset()
      onSolicitado(data)
    } catch (e) {
      // El conflicto (ya es tuyo, otro movimiento…) es sobre ese predio: va bajo la clave.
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
        <Button variant="outline">Cambio de propietario</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Cambio de propietario</DialogTitle>
          <DialogDescription>
            Confirma con el dueño que el predial esté pagado. Escribe la clave catastral, el motivo y el porcentaje que recibes. Si recibes menos del 100 %, escribe también la CURP o el RFC de quien transmite. Elige «Iniciar trámite» y sube en el expediente tu identificación y la escritura inscrita, la adjudicación o la sentencia, según el motivo. Un Gestor los revisa, realizas el pago y el dueño anterior tiene 15 días hábiles para oponerse antes de que el Director autorice.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo
              control={form.control}
              name="clave"
              etiqueta="Clave catastral"
              ayuda="22 dígitos; viene en la escritura o en el recibo predial."
              autoComplete="off"
              inputMode="numeric"
              className="font-mono"
            />
            <div className="grid gap-x-4 sm:grid-cols-2">
              <CampoOpciones
                control={form.control}
                name="motivo"
                etiqueta="Motivo"
                opciones={[
                  { valor: 'compra', etiqueta: 'Compra o donación' },
                  { valor: 'herencia', etiqueta: 'Herencia' },
                  { valor: 'sentencia', etiqueta: 'Sentencia' },
                ]}
              />
              <Campo control={form.control} name="porcentaje" etiqueta="Parte que recibes (%)" inputMode="decimal" />
            </div>
            <Campo control={form.control} name="transmite" etiqueta="CURP o RFC de quien transmite" opcional autoComplete="off" className="font-mono uppercase" />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Iniciar trámite
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
