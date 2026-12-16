import { zodResolver } from '@hookform/resolvers/zod'
import { useEffect } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { useSolicitarCambioPropietario } from '@/lib/api/endpoints/ordenes/ordenes'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { SolicitudCambioPropietario } from '@/lib/api/modelos/solicitudCambioPropietario.zod'
import { claveCatastral } from '@/lib/esquemas/comunes'
import { useFormularioUnico } from '@/lib/envio'
import { aplicarErrorApi } from '@/lib/formulario'

const esquema = SolicitudCambioPropietario.extend({
  clave: claveCatastral,
  motivo: z.enum(['compra', 'herencia', 'sentencia'], 'Elige el motivo'),
  porcentaje: z.coerce.number('Escribe un número').gt(0, 'Va de 0.01 a 100').max(100, 'Va de 0.01 a 100'),
  transmite: z.string().trim().optional(),
}).refine((d) => d.porcentaje === 100 || !!d.transmite, { path: ['transmite'], message: 'Escribe la CURP o el RFC de quien transmite' })

/** RF-MOV-11: por compra, herencia o sentencia; no muestra nada del predio hasta que se autoriza. Va en su propia pantalla (/mis-predios/cambio-propietario). */
export function FormularioCompra({
  onSolicitado,
  onCancelar,
}: {
  onSolicitado: (t: DetalleTramiteOutput) => void
  onCancelar: () => void
}) {
  const solicitar = useSolicitarCambioPropietario()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { clave: '', motivo: 'compra' as const, porcentaje: 100, transmite: '' } })
  // #1062: con menos del 100 % hay que decir quién transmite (la API exige lo mismo).
  const recibe = Number(useWatch({ control: form.control, name: 'porcentaje' }))
  const motivo = useWatch({ control: form.control, name: 'motivo' })
  const parcial = recibe > 0 && recibe < 100
  const { clearErrors } = form
  useEffect(() => {
    if (!parcial) clearErrors('transmite')
  }, [parcial, clearErrors])

  const unaVez = useFormularioUnico()
  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await solicitar.mutateAsync({ data: { ...datos, transmite: datos.transmite || null } })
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
    <div className="grid gap-6 lg:grid-cols-[minmax(0,3fr)_minmax(18rem,2fr)] lg:items-start lg:gap-10">
      {/* En pantalla ancha, los pasos del trámite van al lado del formulario; en el teléfono, primero. */}
      <section aria-labelledby="pasos-cambio" className="rounded-xl bg-muted p-4 lg:order-last sm:p-5">
        <h2 id="pasos-cambio" className="font-semibold">Cómo sigue</h2>
        <ol className="mt-2 flex list-decimal flex-col gap-2 pl-5 text-sd">
          <li>Confirma con el dueño que el predial esté pagado.</li>
          <li>Escribe la clave catastral, el motivo y el porcentaje que recibes. Si recibes menos del 100 %, escribe también la CURP o el RFC de quien transmite.</li>
          <li>Elige «Iniciar trámite» y sube en el expediente la escritura inscrita, la adjudicación o la sentencia, según el motivo.</li>
          <li>Un Gestor revisa los documentos y realizas el pago.</li>
          <li>El dueño anterior tiene 15 días hábiles para oponerse; después el Director autoriza.</li>
        </ol>
        <h3 className="mt-4 font-semibold">Si la herencia es entre varios</h3>
        <p className="mt-1 text-sd">
          Cada heredero pide su parte desde su cuenta, y los trámites pueden avanzar al mismo tiempo. El predio queda a nombre de todos. Para partir el terreno, después se pide una subdivisión.
        </p>
      </section>
      <div className="min-w-0">
        <Form {...form}>
          <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate className="flex flex-col gap-2">
            <Campo
              control={form.control}
              name="clave"
              etiqueta="Clave catastral"
              ayuda="22 dígitos; viene en la escritura o en el recibo predial."
              autoComplete="off"
              inputMode="numeric"
              className="font-mono"
            />
            <div className="grid items-start gap-x-4 sm:grid-cols-2">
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
              {/* Los dos textos caben en el espacio reservado: cambiar el motivo no mueve lo de abajo. */}
              <div className="**:data-[slot=form-description]:min-h-10">
                <Campo
                  control={form.control}
                  name="porcentaje"
                  etiqueta="Parte que recibes (%)"
                  ayuda={motivo === 'herencia' ? 'Solo tu parte del predio completo. Los demás herederos piden la suya.' : 'Del predio completo.'}
                  inputMode="decimal"
                />
              </div>
            </div>
            <Campo
              control={form.control}
              name="transmite"
              etiqueta="CURP o RFC de quien transmite"
              opcional={!parcial}
              obligatorio={parcial}
              ayuda={parcial ? 'Obligatorio porque recibes menos del 100 %.' : 'Solo es obligatorio si recibes menos del 100 %.'}
              autoComplete="off"
              className="font-mono uppercase"
            >
              {/* Pasar por el campo sin escribir no marca error; vacío se avisa al enviar. */}
              {(p) => <Input {...p} onBlur={(e) => e.target.value && p.onBlur?.(e)} />}
            </Campo>
            <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
              <Button type="button" variant="outline" onClick={onCancelar} disabled={form.formState.isSubmitting}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Iniciar trámite
              </Button>
            </div>
            {/* Junto al botón: no empuja el formulario ni queda fuera de la vista. */}
            <ErrorFormulario mensaje={form.formState.errors.root?.message} className="min-h-0" />
          </form>
        </Form>
      </div>
    </div>
  )
}
