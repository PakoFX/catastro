import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useSolicitarCambioPropietario } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { SolicitudCambioPropietario } from '@/lib/api/modelos/solicitudCambioPropietario.zod'
import { claveCatastral } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = SolicitudCambioPropietario.extend({ clave: claveCatastral })

/** RF-MOV-02: quien compró un predio pide el cambio de propietario con la clave catastral. */
export function DialogoCompra({ onSolicitado }: { onSolicitado: (t: DetalleTramiteOutput) => void }) {
  const [abierto, setAbierto] = useState(false)
  const solicitar = useSolicitarCambioPropietario()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { clave: '' } })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await solicitar.mutateAsync({ data: datos })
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
        <Button variant="outline">Registrar una compra</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Cambio de propietario</DialogTitle>
          <DialogDescription>
            Si compraste un predio, ponlo a tu nombre. Después subes tu INE y la escritura; ventanilla los revisa y el propietario anterior
            tiene 5 días hábiles para oponerse antes de que el Director autorice.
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
