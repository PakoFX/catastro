import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { Lock } from 'lucide-react'
import { useEffect, type ComponentProps } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { PrediosSugeridos } from '@/components/predios/PrediosSugeridos'
import { UltimaRevision } from '@/components/predios/UltimaRevision'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Form, FormControl, FormField, FormItem, FormLabel } from '@/components/ui/form'
import {
  getSolicitudesVinculacionQueryKey,
  usePedirVinculacionPorNombre,
  useSolicitudesVinculacion,
  useSugerenciasVinculacion,
  useVincular,
} from '@/lib/api/endpoints/predios/predios'
import { MiPredio, type MiPredioOutput } from '@/lib/api/modelos'
import { curp, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

const LARGO_FOLIO = 5
const esquema = z
  .object({
    identificador: z.string().trim().toUpperCase(),
    otro_identificador: z.boolean(),
    folio_recibo: z.string().trim().toUpperCase().min(LARGO_FOLIO, 'Escribe el folio tal como aparece en el recibo'),
  })
  // La revisión del Gestor solo lleva el folio: la CURP o el RFC del padrón es justo lo que no coincide.
  .refine((v) => v.otro_identificador || curp.safeParse(v.identificador).success || rfc.safeParse(v.identificador).success, {
    path: ['identificador'],
    message: 'Escribe la CURP (18 caracteres) o el RFC (12 o 13) del propietario',
  })

/** #1134: un dato que no se cambia aquí se ve fijo: fondo gris, candado y sin el anillo de foco de un campo que se escribe. */
function CampoFijo(props: ComponentProps<'input'>) {
  return (
    <div className="relative">
      <Lock aria-hidden className="pointer-events-none absolute top-1/2 left-3 size-5 -translate-y-1/2 text-muted-foreground" />
      <Input {...props} readOnly aria-readonly className="cursor-default border-transparent bg-muted ps-11 uppercase focus-visible:border-transparent focus-visible:ring-0" />
    </div>
  )
}

/**
 * RF-VIN-01/02: vincula un predio con la CURP o RFC del propietario y el folio del último recibo predial. El ciudadano
 * solo vincula predios a su nombre (#959): su CURP o RFC sale de la cuenta y no se edita (#1066). La persona moral
 * (`ajenos`) escribe la del propietario; si es otra persona, se le pide permiso.
 * RF-VIN-05: con la casilla marcada, el mismo folio y el mismo botón piden que lo revise un Gestor.
 */
export function FormularioVincular({
  identificadorPropio,
  ajenos = false,
  onVinculado,
  onEnviada,
  onCancelar,
}: {
  identificadorPropio?: string | null
  ajenos?: boolean
  onVinculado: (predio: MiPredioOutput) => Promise<void>
  /** #638: los datos son de otra persona; el predio se verá cuando el dueño acepte. */
  onEnviada: () => void
  onCancelar: () => void
}) {
  const queryClient = useQueryClient()
  const vincular = useVincular()
  const pedirRevision = usePedirVinculacionPorNombre()
  const sugerencias = useSugerenciasVinculacion()
  const solicitudes = useSolicitudesVinculacion()
  const form = useForm({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { identificador: identificadorPropio ?? '', otro_identificador: false, folio_recibo: '' },
  })
  // La cuenta puede llegar después de abrir la pantalla.
  const propio = ajenos ? undefined : identificadorPropio || sugerencias.data?.data.identificador
  const { setValue, getValues } = form
  useEffect(() => {
    if (propio && !getValues('identificador')) setValue('identificador', propio)
  }, [propio, getValues, setValue])

  const [identificador, revision, folio] = form.watch(['identificador', 'otro_identificador', 'folio_recibo'])
  const enviando = form.formState.isSubmitting
  // #1042: el botón desactivado dice por qué.
  const falta = !revision && !identificador.trim()
    ? ajenos ? 'Escribe la CURP o el RFC del propietario.' : sugerencias.isPending ? 'Estamos cargando tu CURP o RFC.' : 'No pudimos leer tu CURP o RFC. Recarga la página.'
    : folio.trim().length < LARGO_FOLIO ? 'Escribe el folio.' : undefined

  async function enviar({ identificador, otro_identificador, folio_recibo }: z.output<typeof esquema>) {
    try {
      if (otro_identificador) {
        await pedirRevision.mutateAsync({ data: { folio_recibo } })
        toast.success('Solicitud enviada. Un Gestor la revisará.')
        await queryClient.invalidateQueries({ queryKey: getSolicitudesVinculacionQueryKey() })
        return
      }
      const persona = identificador.length === 18 ? { curp: identificador } : { rfc: identificador }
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
    <div className="grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,22rem)] lg:items-start lg:gap-10">
      <Form {...form}>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex min-w-0 flex-col gap-4">
          <Campo
            control={form.control}
            name="identificador"
            etiqueta={ajenos ? 'CURP o RFC del propietario' : 'Tu CURP o RFC'}
            ayuda={ajenos ? 'Si el predio es de otra persona, lo verás cuando acepte desde su cuenta.' : 'Es la de tu cuenta y no se puede cambiar aquí.'}
            autoComplete="off"
            readOnly={!ajenos}
            className="uppercase"
          >
            {/* #1134: la propia se ve fija: fondo gris, candado y sin el anillo de foco de un campo que se escribe. */}
            {ajenos ? undefined : (campo) => <CampoFijo {...campo} />}
          </Campo>
          <FormField
            control={form.control}
            name="otro_identificador"
            render={({ field }) => (
              <FormItem className="flex min-h-12 items-center gap-3 rounded-lg border border-border px-4 py-3 has-checked:border-primary">
                <FormControl>
                  <input
                    type="checkbox"
                    className="size-5 shrink-0 accent-primary"
                    checked={field.value}
                    onBlur={field.onBlur}
                    onChange={(e) => {
                      field.onChange(e.target.checked)
                      // Los errores eran de la otra petición.
                      form.clearErrors()
                    }}
                  />
                </FormControl>
                <FormLabel className="leading-snug font-normal">
                  {ajenos ? 'El predio está a nombre de la empresa, pero con otro RFC' : 'El predio está a mi nombre, pero con otra CURP o RFC'}
                </FormLabel>
              </FormItem>
            )}
          />
          {/* En teléfono el error del folio ocupa dos renglones: se reservan para que el botón no baje. */}
          <div className="max-sm:**:data-[slot=form-message]:min-h-10">
            <Campo
              control={form.control}
              name="folio_recibo"
              etiqueta="Folio del último recibo predial"
              ayuda="Viene en la esquina superior del recibo, por ejemplo TES-2026-0001234."
              autoComplete="off"
              className="font-mono uppercase"
            />
          </div>
          {/* Los dos textos miden lo mismo: marcar la casilla no mueve los botones. */}
          <p className="min-h-12 text-b1 xl:min-h-6 text-muted-foreground">
            {revision
              ? 'Un Gestor lo revisa con el folio que escribiste. Verás el predio cuando lo apruebe.'
              : 'Si los datos coinciden, agregamos el predio a tu cuenta.'}
          </p>
          <p id="falta-vincular" className="min-h-5 text-sd text-muted-foreground sm:text-right">{!enviando && falta}</p>
          <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
            <Button type="button" variant="outline" onClick={onCancelar} disabled={enviando}>
              Cancelar
            </Button>
            <Button type="submit" className="sm:min-w-64" disabled={!!falta || enviando} aria-describedby="falta-vincular">
              {enviando ? 'Enviando…' : revision ? 'Pedir revisión al Gestor' : 'Vincular'}
            </Button>
          </div>
          {/* Junto al botón: no empuja el formulario ni queda fuera de la vista. */}
          <ErrorFormulario mensaje={form.formState.errors.root?.message} className="min-h-0" />
        </form>
      </Form>
      {/* En pantalla ancha, lo que ayuda a llenar el formulario va a su lado. */}
      <aside className="flex min-w-0 flex-col gap-5 rounded-xl bg-muted p-5">
        <PrediosSugeridos
          sugerencias={sugerencias.data?.data}
          cargando={sugerencias.isPending}
          onElegir={(elegido) => {
            form.setValue('otro_identificador', false)
            form.setValue('identificador', elegido, { shouldValidate: true })
            form.setFocus('folio_recibo')
          }}
        />
        {/* Espera a las sugerencias para no moverse cuando llegan. */}
        {!sugerencias.isPending && <UltimaRevision solicitud={solicitudes.data?.data[0]} />}
      </aside>
    </div>
  )
}
