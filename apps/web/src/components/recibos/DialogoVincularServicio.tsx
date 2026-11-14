import { zodResolver } from '@hookform/resolvers/zod'
import { Plus } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useVincularServicio } from '@/lib/api/endpoints/recibos/recibos'
import { VincularServicioBody } from '@/lib/api/modelos/vincularServicioBody.zod'
import { aplicarErrorApi } from '@/lib/formulario'

// Mismo formato que catalogo.proveedor_servicio.formato_cuenta; la regla real vive en la API.
const FORMATOS = {
  CFE: { regex: /^\d{12}$/, mensaje: 'El RPU de CFE son 12 dígitos', ayuda: 'RPU: 12 dígitos, en la parte superior del recibo de luz.' },
  CMAS: { regex: /^\d{2}-\d{3}-\d{4}$/, mensaje: 'La cuenta de CMAS es como 00-118-4402', ayuda: 'Número de cuenta del recibo de agua, como 00-118-4402.' },
}

const esquema = VincularServicioBody.extend({
  proveedor: z.enum(['CFE', 'CMAS'], 'Elige el proveedor'),
  numero_cuenta: z.string().trim().min(1, 'Escribe el número de cuenta'),
  titular_nombre: z.string().trim().optional(),
}).superRefine((v, ctx) => {
  const f = FORMATOS[v.proveedor]
  if (!f.regex.test(v.numero_cuenta.replace(/\s/g, ''))) ctx.addIssue({ code: 'custom', path: ['numero_cuenta'], message: f.mensaje })
})

/** RF-41: vincula el RPU de CFE o la cuenta de CMAS a la vivienda. */
export function DialogoVincularServicio({ predio, onVinculado }: { predio: string; onVinculado: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const vincular = useVincularServicio()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { proveedor: 'CFE' as const, numero_cuenta: '', titular_nombre: '' },
  })
  const proveedor = form.watch('proveedor')

  async function enviar(v: z.output<typeof esquema>) {
    try {
      await vincular.mutateAsync({ uuid: predio, data: { ...v, titular_nombre: v.titular_nombre || null } })
      setAbierto(false)
      form.reset()
      onVinculado()
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button size="sm">
          <Plus aria-hidden /> Vincular servicio
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Vincular servicio</DialogTitle>
          <DialogDescription>Liga tu contrato de luz o agua a esta vivienda para ver sus recibos.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <CampoOpciones
              control={form.control}
              name="proveedor"
              etiqueta="Proveedor"
              opciones={[
                { valor: 'CFE', etiqueta: 'CFE · luz' },
                { valor: 'CMAS', etiqueta: 'CMAS · agua' },
              ]}
            />
            <Campo
              control={form.control}
              name="numero_cuenta"
              etiqueta={proveedor === 'CFE' ? 'RPU' : 'Número de cuenta'}
              ayuda={FORMATOS[proveedor].ayuda}
              autoComplete="off"
              inputMode={proveedor === 'CFE' ? 'numeric' : 'text'}
              className="font-mono"
            />
            <Campo control={form.control} name="titular_nombre" etiqueta="Titular como aparece en el recibo" opcional autoComplete="name" />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Vincular
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
