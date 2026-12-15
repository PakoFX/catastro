import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoCasilla, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { useCrearTipoDocumento, useEditarTipoDocumento } from '@/lib/api/endpoints/administracion/administracion'
import { CrearTipoDocumentoBody } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'

export const APLICA_A = [
  { valor: 'ambas', etiqueta: 'Persona física y moral' },
  { valor: 'fisica', etiqueta: 'Solo persona física' },
  { valor: 'moral', etiqueta: 'Solo persona moral' },
]
// Radix no acepta valor vacío: «manual» es «sin validador».
const VALIDADORES = [
  { valor: 'manual', etiqueta: 'Revisión manual' },
  { valor: 'ine', etiqueta: 'INE (automático)' },
  { valor: 'predial', etiqueta: 'Recibo predial (automático)' },
]

const esquema = CrearTipoDocumentoBody.extend({
  clave: z.string().trim().toUpperCase().regex(/^[A-Z][A-Z0-9_]{1,29}$/, 'Mayúsculas, dígitos y _; empieza con letra (2 a 30)'),
  nombre: z.string().trim().min(3, 'Entre 3 y 120 caracteres').max(120, 'Entre 3 y 120 caracteres'),
  aplica_a: z.string().min(1, 'Elige a quién aplica'),
  validador: z.string(),
  vigencia_dias: z.string().regex(/^$|^\d{1,4}$/, 'Número de días').refine((v) => v === '' || (+v >= 1 && +v <= 3650), 'Entre 1 y 3650 días'),
})
type Datos = z.input<typeof esquema>

/** Fila del catálogo tal como la manda `GET /catalogos/tipo_documento`. */
export type FilaTipoDocumento = Record<string, string | null | undefined>

/** Alta (sin `inicial`) o cambio de un tipo de documento. La clave no cambia. */
export function DialogoTipoDocumento({ inicial, disparador, onHecho }: { inicial?: FilaTipoDocumento; disparador: ReactNode; onHecho: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const crear = useCrearTipoDocumento()
  const editar = useEditarTipoDocumento()
  const valores = (): Datos => ({
    clave: inicial?.clave ?? '',
    nombre: inicial?.nombre ?? '',
    aplica_a: inicial?.aplica_a ?? 'ambas',
    requiere_ambos_lados: inicial?.requiere_ambos_lados === 'true',
    validador: inicial?.validador ?? 'manual',
    vigencia_dias: inicial?.vigencia_dias ?? '',
  })
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: valores() })

  async function enviar({ clave, validador, vigencia_dias, ...resto }: z.output<typeof esquema>) {
    const cuerpo = { ...resto, validador: validador === 'manual' ? null : validador, vigencia_dias: vigencia_dias ? +vigencia_dias : null }
    try {
      if (inicial) await editar.mutateAsync({ clave, data: cuerpo })
      else await crear.mutateAsync({ data: { ...cuerpo, clave } })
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
          <DialogTitle>{inicial ? `Editar ${inicial.clave}` : 'Nuevo tipo de documento'}</DialogTitle>
          <DialogDescription>Los requisitos de cada trámite piden documentos de este catálogo.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <div className="grid gap-x-4 sm:grid-cols-[10rem_1fr]">
              <Campo control={form.control} name="clave" etiqueta="Clave" className="font-mono uppercase" disabled={!!inicial} autoComplete="off" />
              <Campo control={form.control} name="nombre" etiqueta="Nombre" autoComplete="off" />
            </div>
            <div className="grid gap-x-4 sm:grid-cols-2">
              <CampoOpciones control={form.control} name="aplica_a" etiqueta="Aplica a" opciones={APLICA_A} />
              <CampoOpciones control={form.control} name="validador" etiqueta="Validación" opciones={VALIDADORES} />
            </div>
            <Campo control={form.control} name="vigencia_dias" etiqueta="Antigüedad máxima (días)" opcional inputMode="numeric" ayuda="Vacío: no vence." />
            <CampoCasilla control={form.control} name="requiere_ambos_lados" etiqueta="Se sube por ambos lados" />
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
