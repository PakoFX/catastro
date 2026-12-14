import { zodResolver } from '@hookform/resolvers/zod'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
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
 * habla del predio de otra persona; sin probarla, primero ofrece validar la identidad.
 */
export function DialogoVincular({
  probada,
  ajenos = false,
  abiertoAlInicio = false,
  onVinculado,
}: {
  probada?: boolean
  ajenos?: boolean
  /** #955: llega abierto desde el asistente. */
  abiertoAlInicio?: boolean
  onVinculado: (predio: MiPredioOutput) => void
}) {
  const [abierto, setAbierto] = useState(abiertoAlInicio)
  const vincular = useVincular()
  const sugerencias = useSugerenciasVinculacion({ query: { enabled: abierto } })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { identificador: '', folio_recibo: '' } })

  async function enviar({ identificador, folio_recibo }: z.output<typeof esquema>) {
    const persona = identificador.length === 18 ? { curp: identificador } : { rfc: identificador }
    try {
      const r = await vincular.mutateAsync({ data: { ...persona, folio_recibo } })
      setAbierto(false)
      form.reset()
      // #638: los datos son de otra persona; nada se muestra hasta que el dueño acepte.
      if (r.status === 202) toast.success('Solicitud enviada. Verás el predio cuando el dueño acepte desde su cuenta.')
      else onVinculado(MiPredio.parse(r.data))
    } catch (e) {
      const error = aplicarErrorApi(form, e)
      if (error.status === 429) form.setError('root', { message: 'Demasiados intentos. Espera una hora antes de volver a intentar.' })
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button>Vincular predio</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Vincular un predio</DialogTitle>
          <DialogDescription>
            {!ajenos
              ? 'Escribe tu CURP o RFC y copia el folio del último recibo predial de ese predio. Solo puedes vincular predios a tu nombre.'
              : probada
              ? 'Para el predio de otra persona: escribe su CURP o RFC y copia el folio de su último recibo predial. Lo verás cuando acepte desde su cuenta.'
              : 'Escribe la CURP o el RFC del propietario y copia el folio del último recibo predial. Después elige «Vincular».'}
          </DialogDescription>
        </DialogHeader>
        {probada === false && (
          <p className="rounded-md border border-border bg-muted p-3 text-sd">
            ¿No tienes el recibo? Valida tu identidad en{' '}
            <Link to="/identidad" className="font-semibold underline" onClick={() => setAbierto(false)}>
              Mi identidad
            </Link>{' '}
            y tus predios aparecerán solos, sin folio.
          </p>
        )}
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo control={form.control} name="identificador" etiqueta={ajenos ? 'CURP o RFC del propietario' : 'Tu CURP o RFC'} autoComplete="off" className="uppercase" />
            <Campo
              control={form.control}
              name="folio_recibo"
              etiqueta="Folio del último recibo predial"
              ayuda="Viene en la esquina superior del recibo, por ejemplo TES-2026-0001234."
              autoComplete="off"
              className="font-mono uppercase"
            />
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
        <RevisionPorNombre folio={form.watch('folio_recibo')} abierto={abierto} />
        <PrediosSugeridos
          sugerencias={sugerencias.data?.data}
          cargando={sugerencias.isPending}
          onElegir={(identificador) => {
            form.setValue('identificador', identificador, { shouldValidate: true })
            form.setFocus('folio_recibo')
          }}
        />
      </DialogContent>
    </Dialog>
  )
}
