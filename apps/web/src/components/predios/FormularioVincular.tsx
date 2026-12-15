import { zodResolver } from '@hookform/resolvers/zod'
import { Link } from '@tanstack/react-router'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { PrediosSugeridos } from '@/components/predios/PrediosSugeridos'
import { RevisionPorNombre } from '@/components/predios/RevisionPorNombre'
import { Form } from '@/components/ui/form'
import { useSugerenciasVinculacion, useVincular } from '@/lib/api/endpoints/predios/predios'
import { MiPredio, type MiPredioOutput } from '@/lib/api/modelos'
import { curp, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = z.object({
  identificador: z
    .string()
    .trim()
    .toUpperCase()
    .refine((v) => curp.safeParse(v).success || rfc.safeParse(v).success, 'Escribe la CURP (18 caracteres) o el RFC (12 o 13) del propietario'),
  folio_recibo: z.string().trim().toUpperCase().min(5, 'Escribe el folio tal como aparece en el recibo'),
})

/**
 * RF-VIN-01/02: vincula un predio con la CURP o RFC del propietario y el folio del último recibo predial. Si los datos
 * son de otra persona, a la persona moral (`ajenos`) se le pide permiso al dueño; el ciudadano solo vincula predios a
 * su nombre (#959).
 * RF-VIN-05: debajo sugiere los predios que están a la CURP o RFC de la cuenta; elegir uno llena el dato. Si el predio
 * solo coincide por nombre, con el mismo folio se pide que lo revise un Gestor.
 * #855: el folio es un atajo, no un requisito. Con la identidad probada los predios propios aparecen solos y el diálogo
 * habla del predio de otra persona; sin probarla, primero ofrece validar la identidad. Va en su propia pantalla
 * (/mis-predios/vincular).
 */
export function FormularioVincular({
  identificadorPropio,
  probada,
  ajenos = false,
  onVinculado,
  onEnviada,
  onCancelar,
}: {
  identificadorPropio?: string | null
  probada?: boolean
  ajenos?: boolean
  onVinculado: (predio: MiPredioOutput) => Promise<void>
  /** #638: los datos son de otra persona; el predio se verá cuando el dueño acepte. */
  onEnviada: () => void
  onCancelar: () => void
}) {
  const vincular = useVincular()
  const sugerencias = useSugerenciasVinculacion()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { identificador: identificadorPropio ?? '', folio_recibo: '' } })

  async function enviar({ identificador, folio_recibo }: z.output<typeof esquema>) {
    const persona = identificador.length === 18 ? { curp: identificador } : { rfc: identificador }
    try {
      const r = await vincular.mutateAsync({ data: { ...persona, folio_recibo } })
      // #638: los datos son de otra persona; nada se muestra hasta que el dueño acepte.
      if (r.status === 202) {
        toast.success('Solicitud enviada. Verás el predio cuando el dueño acepte desde su cuenta.')
        onEnviada()
      } else await onVinculado(MiPredio.parse(r.data))
    } catch (e) {
      const error = aplicarErrorApi(form, e)
      if (error.status === 429) form.setError('root', { message: 'Demasiados intentos. Espera una hora antes de volver a intentar.' })
    }
  }

  return (
    <div className="grid gap-6 lg:grid-cols-2 lg:items-start lg:gap-10">
      <div className="flex min-w-0 flex-col gap-4">
        <p className="text-b1 text-muted-foreground">
          {identificadorPropio ? 'Tu identificador ya está completo. Copia el folio del último recibo predial. Solo puedes vincular predios a tu nombre.' : !ajenos
            ? 'Escribe tu CURP o RFC y copia el folio del último recibo predial de ese predio. Solo puedes vincular predios a tu nombre.'
            : probada
            ? 'Para el predio de otra persona: escribe su CURP o RFC y copia el folio de su último recibo predial. Lo verás cuando acepte desde su cuenta.'
            : 'Escribe la CURP o el RFC del propietario y copia el folio del último recibo predial. Después elige «Vincular».'}
        </p>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <Campo control={form.control} name="identificador" etiqueta={ajenos ? 'CURP o RFC del propietario' : 'Tu CURP o RFC'} autoComplete="off" className="uppercase" />
            <Campo
              control={form.control}
              name="folio_recibo"
              etiqueta="Folio del último recibo predial"
              ayuda="Viene en la esquina superior del recibo, por ejemplo TES-2026-0001234."
              autoComplete="off"
              className="font-mono uppercase"
            />
            <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
              <Button type="button" variant="outline" onClick={onCancelar} disabled={form.formState.isSubmitting}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Vincular
              </Button>
            </div>
            {/* Junto al botón: no empuja el formulario ni queda fuera de la vista. */}
            <ErrorFormulario mensaje={form.formState.errors.root?.message} className="min-h-0" />
          </form>
        </Form>
        <RevisionPorNombre folio={form.watch('folio_recibo')} abierto />
      </div>
      {/* En pantalla ancha, lo que ayuda a llenar el formulario va a su lado. */}
      <div className="flex min-w-0 flex-col gap-4">
        {probada === false && (
          <p className="rounded-md border border-border bg-muted p-3 text-sd">
            ¿No tienes el recibo? Valida tu identidad en{' '}
            <Link to="/identidad" className="font-semibold underline">
              Mi identidad
            </Link>{' '}
            y tus predios aparecerán solos, sin folio.
          </p>
        )}
        <PrediosSugeridos
          sugerencias={sugerencias.data?.data}
          cargando={sugerencias.isPending}
          onElegir={(identificador) => {
            form.setValue('identificador', identificador, { shouldValidate: true })
            form.setFocus('folio_recibo')
          }}
        />
      </div>
    </div>
  )
}
