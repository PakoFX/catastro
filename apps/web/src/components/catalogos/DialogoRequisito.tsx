import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoCasilla, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { APLICA_A } from '@/components/catalogos/DialogoTipoDocumento'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useGuardarRequisito } from '@/lib/api/endpoints/administracion/administracion'
import { GuardarRequisitoBody } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'
import { TIPOS_TRAMITE } from '@/lib/tramites'

const esquema = GuardarRequisitoBody.extend({
  tipo_tramite: z.string().min(1, 'Elige el trámite'),
  documento: z.string().min(1, 'Elige el documento'),
  tipo_persona: z.string(),
  condicion: z.string().trim().refine((c) => c === '' || (c.length >= 3 && c.length <= 200), 'Entre 3 y 200 caracteres'),
})
type Datos = z.input<typeof esquema>

/** Alta o cambio de un requisito (trámite + documento es la llave). */
export function DialogoRequisito({
  inicial,
  documentos,
  disparador,
  onHecho,
}: {
  inicial?: Datos
  documentos: { valor: string; etiqueta: string }[]
  disparador: ReactNode
  onHecho: () => void
}) {
  const [abierto, setAbierto] = useState(false)
  const guardar = useGuardarRequisito()
  const valores = (): Datos => inicial ?? { tipo_tramite: '', documento: '', tipo_persona: 'ambas', obligatorio: true, condicion: '' }
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: valores() })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      await guardar.mutateAsync({ data: { ...datos, condicion: datos.condicion || null } })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    onHecho()
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a && form.reset(valores()))}>
      <DialogTrigger asChild>{disparador}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{inicial ? 'Editar requisito' : 'Nuevo requisito'}</DialogTitle>
          <DialogDescription>Aplica a los trámites que se soliciten desde ahora.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <div className="grid gap-x-4 sm:grid-cols-2">
              <CampoOpciones
                control={form.control}
                name="tipo_tramite"
                etiqueta="Trámite"
                disabled={!!inicial}
                opciones={Object.entries(TIPOS_TRAMITE).map(([valor, etiqueta]) => ({ valor, etiqueta }))}
              />
              <CampoOpciones control={form.control} name="documento" etiqueta="Documento" disabled={!!inicial} opciones={documentos} />
            </div>
            <CampoOpciones control={form.control} name="tipo_persona" etiqueta="Lo presenta" opciones={APLICA_A} />
            <Campo control={form.control} name="condicion" etiqueta="Condición" opcional placeholder="Solo si no es el propietario" />
            <CampoCasilla control={form.control} name="obligatorio" etiqueta="Obligatorio" />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Guardar
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
